using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Hosting;

namespace LuaToolsGui.Services.Backups;

public enum ManifestBackupRestoreFailure
{
    None,
    Disabled,
    NotFound,
    SteamNotFound,
    VerificationFailed,
    InstallRefused,
    InstallFailed,
}

public sealed record ManifestBackupRestoreResult(
    bool Ok,
    bool LuaInstalled,
    int ManifestCount,
    ManifestBackupRestoreFailure Failure,
    string? Error);

/// <summary>Installed games against the vault: how many are installed and which have no backup yet.</summary>
public sealed record ManifestCoverage(int Installed, IReadOnlyList<long> Missing)
{
    /// <summary>"Steamworks Common Redistributables": Steam installs it beside the games, but it is a bundle of
    /// runtimes with no game to back up and no package the exporter could build.</summary>
    private const long SteamworksRedistributables = 228980;

    public static ManifestCoverage From(IEnumerable<long> installed, IEnumerable<long> backedUp)
    {
        var have = backedUp.ToHashSet();
        var all = installed.Where(static id => id != SteamworksRedistributables).Distinct().ToList();
        return new(all.Count, [.. all.Where(id => !have.Contains(id)).Order()]);
    }
}

/// <summary>
/// The app-facing manifest backup: decides whether it is on, backs a game up after every install, runs the
/// "back up existing games" batch, stages a verified backup when a download source fails, and exposes
/// discovery + explicit restore for the local bridge.
/// </summary>
/// <remarks>
/// <para><b>Off by default</b> (<see cref="ManifestBackupMode.Disabled"/>). Nothing here ever contacts the
/// network: the backup is built from the lua in stplug-in and the manifests already in depotcache.</para>
///
/// <para><b>A backup never breaks an install.</b> The post-install pass runs on its own thread after the install
/// has finished; any failure is logged and shown as a warning toast, and the installed game is left alone.
/// A game that is new or changed in the vault gets a short confirmation toast; an unchanged one is silent.</para>
///
/// <para><b>Missed backups are caught up</b> by <see cref="CatchUpAsync"/>: once at startup, and again when a
/// destination drive that was offline comes back.</para>
/// </remarks>
public sealed class ManifestBackupService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly SteamService _steam;
    private readonly LuaInstaller _installer;
    private readonly SteamAppListCache _appList;
    private readonly ToastService _toasts;

    /// <summary>One pass at a time: the batch and post-install passes write the same folders.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly CancellationTokenRegistration _shutdownReg;

    public ManifestBackupService(
        SettingsService settings, SteamService steam, LuaInstaller installer, SteamAppListCache appList,
        ToastService toasts, IHostApplicationLifetime? lifetime = null)
    {
        _settings = settings;
        _steam = steam;
        _installer = installer;
        _appList = appList;
        _toasts = toasts;
        _shutdownReg = lifetime?.ApplicationStopping.Register(CancelShutdown) ?? default;
    }

    private void CancelShutdown()
    {
        try { _shutdown.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>The shutdown token, already cancelled once the service is disposed: a pass that starts during
    /// teardown cancels cleanly instead of throwing <see cref="ObjectDisposedException"/>.</summary>
    private CancellationToken ShutdownToken
    {
        get
        {
            try { return _shutdown.Token; }
            catch (ObjectDisposedException) { return new CancellationToken(canceled: true); }
        }
    }

    /// <summary>Restores in flight, by appid: a second request for the same game joins the first.</summary>
    private readonly ConcurrentDictionary<long, Lazy<Task<ManifestBackupRestoreResult>>> _restoring = new();
    private readonly ConcurrentDictionary<long, int> _pendingBackups = new(); // post-install backups not finished yet
    private int _batchRuns;

    /// <summary>
    /// True while this service is restoring <paramref name="appId"/>, still has its post-install backup pending,
    /// or a "back up all" pass is reading every game. Game cleanup refuses then (fail-closed) instead of deleting
    /// files a backup is copying or a restore is installing.
    /// </summary>
    public bool IsBusyWith(long appId) =>
        Volatile.Read(ref _batchRuns) > 0 || _restoring.ContainsKey(appId) || _pendingBackups.ContainsKey(appId);

    private void MarkPending(long appId) => _pendingBackups.AddOrUpdate(appId, 1, static (_, n) => n + 1);

    private void UnmarkPending(long appId)
    {
        while (_pendingBackups.TryGetValue(appId, out int n))
        {
            bool done = n <= 1
                ? _pendingBackups.TryRemove(KeyValuePair.Create(appId, n))
                : _pendingBackups.TryUpdate(appId, n - 1, n);
            if (done) return;
        }
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelShutdown();
        _shutdownReg.Dispose();
        _shutdown.Dispose();
        // Only when free: a pass still inside would hit ObjectDisposedException on its Release.
        if (_gate.Wait(0)) _gate.Dispose();
    }

    /// <summary>Enter <c>_gate</c>. The token is checked first because a pass that starts after
    /// <see cref="Dispose"/> must cancel, not throw <see cref="ObjectDisposedException"/>.</summary>
    private Task EnterGateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return _gate.WaitAsync(ct);
    }

    /// <summary>The lua inside the game's vault backup, read through the full restore gate; null when the vault is
    /// off, there is no backup or it does not verify. Read-only (Depots comparator).</summary>
    public string? ReadBackupLua(long appId) =>
        ActiveFolder is { } dest ? ManifestBackupStore.ReadVerifiedLua(appId, dest)?.Lua : null;

    /// <summary>The destination when the feature is on AND the folder passes the policy; otherwise null.</summary>
    public string? ActiveFolder =>
        _settings.ManifestBackupMode == ManifestBackupMode.LocalFolder &&
        _settings.ManifestBackupFolder is { } folder && IsAcceptableFolder(folder)
            ? folder : null;

    public bool IsAcceptableFolder(string? path) =>
        ManifestBackupPolicy.IsAcceptableDestination(path, _steam.EffectivePath)
        && !ManifestBackupStore.IsLink(path!);

    /// <summary>On and pointed at a folder the policy accepts, judged from the path alone (no disk access), so
    /// the UI thread can ask it without stalling on an offline drive. <see cref="ActiveFolder"/> stays the gate.</summary>
    public bool IsConfigured =>
        _settings.ManifestBackupMode == ManifestBackupMode.LocalFolder &&
        ManifestBackupPolicy.IsAcceptableDestination(_settings.ManifestBackupFolder, _steam.EffectivePath);

    /// <summary>Back up every installed game. Null when the feature is off or Steam is not located.</summary>
    public async Task<ManifestBackupSummary?> BackupAllAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!IsConfigured || _steam.StPlugInDir is not { } plug || _steam.DepotCacheDir is not { } depot)
            return null;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        Interlocked.Increment(ref _batchRuns);
        try
        {
            await EnterGateAsync(linked.Token);
            try
            {
                var summary = await Task.Run(() =>
                {
                    if (ActiveFolder is not { } dest) return null;
                    _installer.WaitForInstallsToSettle(linked.Token); // let a running install finish extracting
                    return ManifestBackupStore.BackupAll(plug, depot, dest, _appList.GetName, progress, linked.Token);
                }, linked.Token);
                if (summary is not null) LogSummary(summary);
                return summary;
            }
            finally
            {
                _gate.Release();
                InvalidateCatalog();
            }
        }
        finally { Interlocked.Decrement(ref _batchRuns); }
    }

    private static void LogSummary(ManifestBackupSummary s)
    {
        AppLog.Log($"manifest backup: batch: {s.Count(ManifestBackupChange.New)} new, " +
                   $"{s.Count(ManifestBackupChange.Updated)} updated, {s.Count(ManifestBackupChange.Unchanged)} unchanged, " +
                   $"{s.Failed} failed, {s.WithoutManifests.Count} without manifests");
        foreach (var g in s.Games.Where(static g => g.Failed))
            AppLog.Log($"WARN manifest backup: batch: {g.AppId} failed: {g.Error}");
    }

    /// <summary>The batch totals as the user reads them (Settings status line and the catch-up toast).</summary>
    internal static string Describe(ManifestBackupSummary s) => string.Format(
        CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_Result,
        s.Count(ManifestBackupChange.New), s.Count(ManifestBackupChange.Updated),
        s.Count(ManifestBackupChange.Unchanged), s.Failed, s.WithoutManifests.Count);

    /// <summary>
    /// Unattended "back up everything": at startup and once the vault's drive is back. Speaks only when
    /// something was saved; failures go to the log. Never throws. Goes through <see cref="BackupAllAsync"/>, so
    /// it holds the pass gate and game cleanup sees every game as busy while it runs.
    /// </summary>
    public async Task CatchUpAsync()
    {
        try
        {
            if (await BackupAllAsync(null, ShutdownToken) is not { } summary) return;
            if (summary.Failed > 0) RetryWhenDriveReturns();
            if (summary.Count(ManifestBackupChange.New) + summary.Count(ManifestBackupChange.Updated) > 0)
                Toast(Resources.Strings.Settings_ManifestBackup_Title, Describe(summary), duration: TimeSpan.FromSeconds(6));
        }
        catch (OperationCanceledException)
        {
            // App shutting down.
        }
        catch (Exception ex)
        {
            AppLog.Log($"WARN manifest backup: background pass failed: {ex.GetType().Name}: {ex.Message}");
            RetryWhenDriveReturns();
        }
    }

    /// <summary>The pending "wait for the drive, then catch up" task; completed when none is waiting.</summary>
    internal Task DriveRetry { get; private set; } = Task.CompletedTask;

    /// <remarks>ponytail: polling once a minute; a device-arrival notification if the delay ever matters.</remarks>
    internal TimeSpan DriveRetryInterval { get; set; } = TimeSpan.FromMinutes(1);

    private int _waitingForDrive;

    private bool IsDriveOffline() =>
        IsConfigured && !ManifestBackupStore.IsDriveAvailable(_settings.ManifestBackupFolder!);

    /// <summary>After a pass failed: if that is because the drive is gone, wait for it (one waiter at a time).</summary>
    private void RetryWhenDriveReturns()
    {
        var ct = ShutdownToken;
        if (ct.IsCancellationRequested || !IsDriveOffline() || Interlocked.Exchange(ref _waitingForDrive, 1) == 1) return;
        DriveRetry = Task.Run(async () =>
        {
            try
            {
                do await Task.Delay(DriveRetryInterval, ct);
                while (IsDriveOffline());
            }
            catch (OperationCanceledException) { return; }
            finally { Volatile.Write(ref _waitingForDrive, 0); }
            await CatchUpAsync();
        }, CancellationToken.None);
    }

    /// <summary><see cref="LuaInstaller.Installed"/> handler: queue a background backup of that game.</summary>
    public void OnInstalled(long appId)
    {
        // Path-only check here: this runs inside the install, on whatever thread installed. The disk-touching
        // ActiveFolder check happens on the pool thread below.
        if (ShutdownToken.IsCancellationRequested || !IsConfigured) return;
        MarkPending(appId); // before the hop: a cleanup right after the install already sees it
        _ = Task.Run(() => BackupAfterInstallAsync(appId));
    }

    private async Task BackupAfterInstallAsync(long appId)
    {
        var ct = ShutdownToken;
        try
        {
            ManifestBackupOutcome outcome;
            // Gate FIRST (async, no thread held), then the blocking barrier: a burst of installs parks at most
            // one pool thread on the install lock instead of one per install.
            await EnterGateAsync(ct);
            try
            {
                _installer.WaitForInstallsToSettle(ct); // the zip's manifests land after Installed fires
                ct.ThrowIfCancellationRequested();
                if (ActiveFolder is not { } dest || _steam.StPlugInDir is not { } plug || _steam.DepotCacheDir is not { } depot)
                    return;

                outcome = ManifestBackupStore.BackupOne(appId, plug, depot, dest, _appList.GetName(appId));
                if (!outcome.Failed) InvalidateCatalog();
            }
            finally { _gate.Release(); }

            // Reported outside the gate: ToastService marshals synchronously to the UI thread.
            if (outcome.Error is { } error)
            {
                RetryWhenDriveReturns();
                Warn(appId, error);
                return;
            }
            AppLog.Log($"manifest backup: {appId} {outcome.Change} ({outcome.ManifestCount} manifest(s))");
            if (outcome.Change is ManifestBackupChange.New or ManifestBackupChange.Updated)
                Toast(Resources.Strings.Settings_ManifestBackup_Title,
                    string.Format(CultureInfo.CurrentCulture, Resources.Strings.ManifestBackup_Toast_Saved, NameOf(appId)));
        }
        catch (OperationCanceledException)
        {
            // App shutting down; exit cleanly without blocking exit or flashing a warning toast.
        }
        catch (Exception ex)
        {
            RetryWhenDriveReturns();
            Warn(appId, ex.Message); // a thread-pool task: an escaping exception would go unobserved
        }
        finally
        {
            UnmarkPending(appId);
        }
    }

    /// <summary>
    /// Build a package for an installed game from Steam's own files (<see cref="SteamLocalPackageExporter"/>) and
    /// store it in the vault. Fail-closed: nothing is written unless every installed depot has its manifest and key.
    /// </summary>
    public async Task<LocalPackageResult> ExportLocalPackageAsync(long appId, CancellationToken ct = default)
    {
        if (!IsConfigured) return new(LocalPackageFailure.BackupDisabled);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        MarkPending(appId); // cleanup must not delete the depotcache manifests being packaged
        try
        {
            await EnterGateAsync(linked.Token);
            try
            {
                var result = await Task.Run(() => ExportCore(appId), linked.Token);
                if (result.Ok) InvalidateCatalog();
                // Ids and counts only: the result type cannot carry a key, and neither does this line.
                AppLog.Log($"manifest backup: local package for {appId}: {result.Failure}, {result.DepotCount} depot(s)" +
                           (result.DepotId is { } depot ? $", blocked by depot {depot}" : ""));
                return result;
            }
            finally { _gate.Release(); }
        }
        finally { UnmarkPending(appId); }
    }

    private LocalPackageResult ExportCore(long appId)
    {
        if (ActiveFolder is not { } dest) return new(LocalPackageFailure.BackupDisabled);
        if (_steam.EffectivePath is not { } root || _steam.DepotCacheDir is not { } depot)
            return new(LocalPackageFailure.SteamNotFound);

        string? acf = new SteamLibraryService(_steam).FindAppInstall(appId)?.AcfPath;
        try
        {
            // The lua path is built from the numeric appid, so it cannot point outside config\stplug-in.
            string? lua = _steam.StPlugInDir is { } plug
                ? Path.Combine(plug, $"{appId.ToString(CultureInfo.InvariantCulture)}.lua") : null;
            return SteamLocalPackageExporter.Export(appId, acf, depot, Path.Combine(root, "config", "config.vdf"), lua,
                dest, _appList.GetName(appId));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"manifest backup: local package for {appId} failed: {ex.GetType().Name}");
            return new(LocalPackageFailure.WriteFailed);
        }
    }

    /// <summary>
    /// Read-only health check of the whole vault (<see cref="ManifestVaultVerifier"/>). Null when the feature is
    /// off. Takes the pass gate per GAME, not for the whole run: it never judges a half-written game, and a
    /// restore or post-install backup waits for one zip at most, not for the whole (possibly hydrating) vault.
    /// </summary>
    /// <exception cref="IOException">The vault folder cannot be listed (drive offline).</exception>
    public async Task<ManifestVaultReport?> VerifyVaultAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!IsConfigured) return null;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        var report = await Task.Run(() =>
        {
            if (ActiveFolder is not { } dest) return null;
            ManifestVaultGame Gated(long appId)
            {
                token.ThrowIfCancellationRequested();
                _gate.Wait(token); // a pool thread (Task.Run below), never the UI thread
                try { return ManifestVaultVerifier.VerifyGame(dest, appId); }
                finally { _gate.Release(); }
            }
            return ManifestVaultVerifier.VerifyVault(dest, progress, token, Gated);
        }, token);
        if (report is null) return null;
        AppLog.Log($"manifest backup: verify: {report.Count(ManifestVaultHealth.Healthy)} healthy, " +
                   $"{report.Count(ManifestVaultHealth.LuaOnly)} lua only, {report.Count(ManifestVaultHealth.Corrupt)} corrupt, " +
                   $"{report.Count(ManifestVaultHealth.Unreadable)} unreadable; index readable={report.IndexReadable}, " +
                   $"missing={report.MissingFromIndex.Count}, stale={report.StaleInIndex.Count}, temps={report.OrphanTemps}");
        foreach (var g in report.Games.Where(static g => g.Problem is not null))
            AppLog.Log($"manifest backup: verify: {g.AppId} {g.Health}: {g.Problem}");
        return report;
    }

    /// <summary>Root discovery catalog for the frontend; returns <c>Enabled: false</c> when off/unconfigured.</summary>
    public (bool Enabled, ManifestBackupIndex? Index) GetIndex()
    {
        if (ActiveFolder is not { } dest) return (false, null);
        return (true, ManifestBackupStore.LoadOrScanIndex(dest));
    }

    /// <summary>Lightweight availability lookup for a single game (zero zip bytes read).</summary>
    public ManifestBackupAppStatus GetAppStatus(long appId)
    {
        if (ActiveFolder is not { } dest)
            return new(Enabled: false, Available: false, HasManifests: false, ManifestCount: 0, UpdatedAtUtc: null);
        return ManifestBackupStore.GetAppStatus(appId, dest);
    }

    /// <summary>
    /// Explicit fail-closed restore from the local backup vault into Steam. A second request for a game whose
    /// restore is still running (a double click, or the bridge's 30 s timeout prompting a retry) joins it rather
    /// than staging and hashing the zip again; installs themselves stay serialized by the installer's lock.
    /// A joiner shares the first caller's <paramref name="ct"/> (today every caller passes the app token).
    /// </summary>
    public Task<ManifestBackupRestoreResult> RestoreAsync(long appId, CancellationToken ct = default)
    {
        var mine = new Lazy<Task<ManifestBackupRestoreResult>>(() => RestoreCoreAsync(appId, ct));
        var running = _restoring.GetOrAdd(appId, mine);
        if (ReferenceEquals(running, mine))
            _ = running.Value.ContinueWith(_ => _restoring.TryRemove(KeyValuePair.Create(appId, mine)),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return running.Value;
    }

    private async Task<ManifestBackupRestoreResult> RestoreCoreAsync(long appId, CancellationToken ct)
    {
        if (!IsConfigured)
            return new(false, false, 0, ManifestBackupRestoreFailure.Disabled, "Manifest backup is not enabled");
        if (_steam.StPlugInDir is null || _steam.DepotCacheDir is null)
            return new(false, false, 0, ManifestBackupRestoreFailure.SteamNotFound, "Steam is not located");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        DownloadedFile? staged = null;

        await EnterGateAsync(linked.Token);
        try
        {
            var (status, stagedFile) = await Task.Run(() =>
            {
                if (ActiveFolder is not { } dest)
                    return (ManifestBackupRestoreFailure.Disabled, (DownloadedFile?)null);
                if (TryStageRestore(appId) is { } file)
                    return (ManifestBackupRestoreFailure.None, file);

                string zipPath = Path.Combine(dest, appId.ToString(CultureInfo.InvariantCulture),
                    $"{appId.ToString(CultureInfo.InvariantCulture)}.zip");
                bool exists = !ManifestBackupStore.IsLink(zipPath) && File.Exists(zipPath);
                return (exists ? ManifestBackupRestoreFailure.VerificationFailed : ManifestBackupRestoreFailure.NotFound,
                    (DownloadedFile?)null);
            }, linked.Token);
            if (stagedFile is null)
            {
                return status switch
                {
                    ManifestBackupRestoreFailure.Disabled => new(false, false, 0, status, "Manifest backup is not enabled"),
                    ManifestBackupRestoreFailure.VerificationFailed => new(false, false, 0, status, "Backup failed integrity verification"),
                    _ => new(false, false, 0, ManifestBackupRestoreFailure.NotFound, "No backup found for this app"),
                };
            }
            staged = stagedFile;
        }
        finally { _gate.Release(); }

        try
        {
            return await InstallStagedAsync(staged, appId, "backup", linked.Token);
        }
        finally
        {
            staged.Discard();
        }
    }

    /// <summary>Install a verified, still-pinned staged zip. The caller discards it.</summary>
    private async Task<ManifestBackupRestoreResult> InstallStagedAsync(
        DownloadedFile staged, long appId, string source, CancellationToken ct)
    {
        var result = await Task.Run(() => _installer.InstallZip(staged.FilePath, appId, source: source), ct);
        if (result.Error is not null)
        {
            AppLog.Log($"manifest backup {source} install refused for {appId}: {LogSanitizer.Sanitize(result.Error)}");
            return new(false, false, 0, ManifestBackupRestoreFailure.InstallRefused,
                "Backup archive was refused by installer validation");
        }
        if (result.AnyFailed)
        {
            AppLog.Log($"manifest backup {source} install failed for {appId}: {result.Failed.Count} entry failure(s)");
            return new(false, result.LuaInstalled, result.ManifestCount, ManifestBackupRestoreFailure.InstallFailed,
                "Failed to install backup files");
        }
        return new(true, result.LuaInstalled, result.ManifestCount, ManifestBackupRestoreFailure.None, null);
    }

    // ── 1.9.5: index export, folder import, custom source, coverage ──

    /// <summary>Write the vault's verified <c>manifest-index.json</c>. Null when the feature is off.</summary>
    public async Task<ManifestIndexExport?> ExportIndexAsync(CancellationToken ct)
    {
        if (!IsConfigured) return null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        await EnterGateAsync(linked.Token);
        try
        {
            var export = await Task.Run(() =>
                ActiveFolder is { } dest ? ManifestPackageExchange.ExportIndex(dest, linked.Token) : null, linked.Token);
            if (export is not null)
                AppLog.Log($"manifest backup: manifest-index.json exported: {export.Exported} game(s), {export.Refused} refused");
            return export;
        }
        finally
        {
            _gate.Release();
            InvalidateCatalog();
        }
    }

    /// <summary>Import a folder of packages into the vault (<see cref="ManifestPackageExchange.ImportFolder"/>).
    /// Null when the feature is off.</summary>
    /// <exception cref="ArgumentException">The folder overlaps the vault.</exception>
    public async Task<ManifestImportSummary?> ImportFolderAsync(
        string folder, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!IsConfigured) return null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        await EnterGateAsync(linked.Token);
        try
        {
            return await Task.Run(() =>
                ActiveFolder is { } dest
                    ? ManifestPackageExchange.ImportFolder(folder, dest, _appList.GetName, progress, linked.Token)
                    : null,
                linked.Token);
        }
        finally
        {
            _gate.Release();
            InvalidateCatalog();
        }
    }

    /// <summary>Path-only custom-source check (no disk access): safe for the UI thread.</summary>
    public bool IsCustomSourceConfigured =>
        _settings.CustomSourceDirectory is { } dir && !string.IsNullOrWhiteSpace(dir) && Path.IsPathFullyQualified(dir)
        && (_settings.ManifestBackupFolder is not { } vault || !ManifestPackageExchange.Overlaps(dir, vault));

    /// <summary>A read-only custom source may be any existing, fully qualified folder that is not a link and does
    /// not overlap the vault (a vault reading itself as a source would loop its own backups back in).</summary>
    public bool IsAcceptableCustomSource(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path)
        && !ManifestBackupStore.IsLink(path)
        && (_settings.ManifestBackupFolder is not { } vault || !ManifestPackageExchange.Overlaps(path, vault));

    /// <summary>The configured custom source when it still passes <see cref="IsAcceptableCustomSource"/>; else null.</summary>
    public string? CustomSource =>
        _settings.CustomSourceDirectory is { } dir && IsAcceptableCustomSource(dir) ? dir : null;

    private readonly Lock _catalogLock = new();
    private (string? Vault, string? Source, DateTime AtUtc, List<LocalPackageHit> Hits)? _catalog;

    /// <summary>Forget the cached offline catalog (after the vault changed).</summary>
    public void InvalidateCatalog()
    {
        lock (_catalogLock) _catalog = null;
    }

    /// <summary>Offline search over the local vault and the custom source. Touches disk: call off the UI thread.</summary>
    public IReadOnlyList<LocalPackageHit> SearchLocalPackages(string query) =>
        ManifestPackageExchange.Search(LocalCatalog(), query);

    /// <summary>Every appid your own vault holds (custom-source packages keep their "Custom" origin badge instead).
    /// Touches disk: call off the UI thread.</summary>
    public HashSet<long> LocalPackageAppIds() =>
        [.. LocalCatalog().Where(static h => h.Origin == LocalPackageOrigin.LocalBackup).Select(static h => h.AppId)];

    /// <summary>Both listings, cached briefly so typing does not re-read a synced folder per keystroke.</summary>
    /// <remarks>ponytail: 60 s TTL + explicit invalidation; watch the folders if staleness ever matters.</remarks>
    private List<LocalPackageHit> LocalCatalog()
    {
        string? vault = ActiveFolder, source = CustomSource;
        lock (_catalogLock)
        {
            if (_catalog is { } c && c.Vault == vault && c.Source == source && DateTime.UtcNow - c.AtUtc < TimeSpan.FromSeconds(60))
                return c.Hits;
        }

        var hits = new List<LocalPackageHit>();
        try
        {
            if (vault is not null) hits.AddRange(ManifestPackageExchange.ListLocalBackup(vault, _appList.GetName));
            if (source is not null) hits.AddRange(ManifestPackageExchange.ListCustomSource(source, _appList.GetName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"manifest backup: offline catalog incomplete: {ex.GetType().Name}");
        }
        lock (_catalogLock) _catalog = (vault, source, DateTime.UtcNow, hits);
        return hits;
    }

    /// <summary>
    /// The Add page's one-click install of an offline package. A local backup goes through <see cref="RestoreAsync"/>
    /// (its restore gate is stricter than the drop screen: lua and manifests only). A custom-source package is copied,
    /// pinned and checked (<see cref="ManifestPackageExchange.StageCustomSource"/>) before the installer sees it.
    /// </summary>
    public async Task<ManifestBackupRestoreResult> InstallLocalPackageAsync(LocalPackageHit hit, CancellationToken ct = default)
    {
        if (hit.Origin == LocalPackageOrigin.LocalBackup) return await RestoreAsync(hit.AppId, ct);
        if (!IsCustomSourceConfigured)
            return new(false, false, 0, ManifestBackupRestoreFailure.Disabled, "No custom source is configured");
        if (_steam.StPlugInDir is null || _steam.DepotCacheDir is null)
            return new(false, false, 0, ManifestBackupRestoreFailure.SteamNotFound, "Steam is not located");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        var (configured, staged) = await Task.Run(() =>
            CustomSource is { } source
                ? (true, ManifestPackageExchange.StageCustomSource(hit.AppId, source, Path.GetTempPath()))
                : (false, null), linked.Token);
        if (!configured)
            return new(false, false, 0, ManifestBackupRestoreFailure.Disabled, "No custom source is configured");
        if (staged is not { } s)
        {
            AppLog.Log($"manifest backup: custom source package for {hit.AppId} refused by verification");
            return new(false, false, 0, ManifestBackupRestoreFailure.VerificationFailed,
                "Package failed integrity verification");
        }

        var file = new DownloadedFile(s.Path, Path.GetFileName(s.Path), Pin: s.Pin, FromBackup: true);
        try { return await InstallStagedAsync(file, hit.AppId, "custom-source", linked.Token); }
        finally { file.Discard(); }
    }

    /// <summary>
    /// Installed games (Steam's appmanifests, fully installed) against the vault's catalog (metadata only).
    /// Null when the feature is off or the Steam library could not be read.
    /// </summary>
    public async Task<ManifestCoverage?> GetCoverageAsync(CancellationToken ct)
    {
        if (!IsConfigured) return null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        return await Task.Run(() =>
        {
            if (ActiveFolder is not { } dest) return null;
            var (games, failed) = new SteamLibraryService(_steam).ScanFullyInstalled();
            var coverage = ManifestCoverage.From(games.Select(static g => g.AppId),
                ManifestBackupStore.LoadOrScanIndex(dest).Games.Select(static g => g.AppId));
            // A partial read that found no game is "unknown", not "nothing is missing".
            if (failed && coverage.Installed == 0) return null;
            if (coverage.Missing.Count > 0)
                AppLog.Log($"manifest backup: coverage: {coverage.Missing.Count} of {coverage.Installed} installed " +
                           $"game(s) without a backup: {string.Join(", ", coverage.Missing)}");
            return coverage;
        }, linked.Token);
    }

    /// <summary>Package every missing game from Steam's own files, one at a time (each takes the pass gate and
    /// keeps an existing backup, <see cref="LocalPackageFailure.ExistingBackup"/>). Ids and counts only in the log.</summary>
    public async Task<(int Generated, int Failed)> GenerateMissingAsync(
        IReadOnlyList<long> missing, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ShutdownToken);
        var token = linked.Token;
        int generated = 0, failed = 0;
        progress?.Report((0, missing.Count));
        try
        {
            for (int i = 0; i < missing.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if ((await ExportLocalPackageAsync(missing[i], token)).Ok) generated++;
                else failed++;
                progress?.Report((i + 1, missing.Count));
            }
        }
        finally { InvalidateCatalog(); }
        return (generated, failed);
    }

    /// <summary>
    /// A verified copy of the game's backup zip, staged in %TEMP% for the installer to consume (and delete), or
    /// null when the feature is off, there is no backup, or it fails verification. Fail-closed by design.
    /// </summary>
    public DownloadedFile? TryStageRestore(long appId)
    {
        if (ActiveFolder is not { } dest) return null;
        try
        {
            if (ManifestBackupStore.StageVerifiedRestore(appId, dest, Path.GetTempPath()) is { } staged)
                return new DownloadedFile(staged.Path, Path.GetFileName(staged.Path), Pin: staged.Pin, FromBackup: true);

            AppLog.Log($"manifest backup: no verified backup to restore for {appId}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"manifest backup: restore of {appId} failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Called from catch blocks of a fire-and-forget task, so it must never throw itself.</summary>
    private void Warn(long appId, string error)
    {
        AppLog.Log($"WARN manifest backup: {appId} failed (install kept): {error}");
        Toast(Resources.Strings.ManifestBackup_Toast_Failed_Title,
            string.Format(CultureInfo.CurrentCulture, Resources.Strings.ManifestBackup_Toast_Failed, NameOf(appId), error),
            error: true, duration: TimeSpan.FromSeconds(8));
    }

    private string NameOf(long appId) => _appList.GetName(appId) ?? appId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Called from fire-and-forget tasks, so it must never throw itself.</summary>
    private void Toast(string title, string message, bool error = false, TimeSpan? duration = null)
    {
        try { _toasts.Show(title, message, error, duration); }
        catch (Exception ex) { AppLog.Log($"manifest backup: toast failed: {ex.GetType().Name}: {ex.Message}"); }
    }
}
