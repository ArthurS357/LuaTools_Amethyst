using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using LuaToolsGui.Models;

namespace LuaToolsGui.Services;

/// <summary>Queried state of the installed AmethystTool vs. the latest published release.</summary>
public sealed record AmethystToolStatus(
    bool Installed,
    string? InstalledTag,   // from the on-disk manifest (null if never installed through this app)
    string? LatestTag,
    bool UpdateAvailable,
    bool Offline);          // couldn't reach GitHub (unreachable, or rate-limited)

/// <summary>
/// Installs / updates AmethystTool — a NATIVE injection plugin whose files live in the Steam install root,
/// where steam.exe loads them.
///
/// <para>
/// The I/O half of the feature. Everything that decides <i>what</i> happens is in
/// <see cref="AmethystToolPlan"/>; this type only carries it out: fetch the release JSON through
/// <see cref="GithubProxy"/> (so blocked regions still work), download the archive pinned to
/// <see cref="AppConfig.AmethystToolOwner"/>/<see cref="AppConfig.AmethystToolRepo"/>, verify it against
/// the digest GitHub published, screen it with <see cref="FixAnalyzer"/>, extract to a staging folder, then
/// back up and copy.
/// </para>
///
/// <para>
/// <b>Verification is fail-closed and that is the point.</b> Two of the four installed files are proxy
/// DLLs loaded by steam.exe, and the bytes can arrive from a third-party mirror. For the pinned release
/// (<see cref="AppConfig.AmethystToolPinnedTag"/>), the compiled-in SHA-256 is required regardless of the
/// digest the release metadata reports; for any other release, a well-formed digest served directly by
/// GitHub is mandatory rather than installing unverified bytes ("couldn't check" must never read as "checked
/// and fine"). When the release JSON arrived through an API mirror (<see cref="GithubProxy.CameFromMirror"/>),
/// any release outside the compiled-in pin is refused before downloading, so a mirror can never vouch for its
/// own bytes (users relying on an API mirror stay on the pinned release until the pin is bumped).
/// </para>
///
/// <para>
/// Modeled on <see cref="PluginInstallerService"/>, including the Steam restart: the DLLs are locked while
/// Steam runs, so an install stops Steam first and relaunches it if it was up.
/// </para>
/// </summary>
public class AmethystToolService(SteamService steam, GithubProxy gh, DownloadNotice notice,
    InstallManifestService manifests, PluginRemovalService removal, UnlockerService unlocker)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Records the tag that was installed, so an update is detectable without re-hashing the
    /// Steam root. Kept beside the app's other state rather than in the Steam root, which stays limited to
    /// exactly the four payload files plus any backup folder.</summary>
    private static string StateDir => Path.Combine(
        AppDataMigrator.CurrentDirectory, "amethysttool");
    private static string ManifestPath => Path.Combine(StateDir, "installed.json");

    /// <summary>Where the release's maintenance CLIs (<see cref="AmethystToolPlan.ToolFiles"/>) are kept for
    /// later use — beside the app's state, not in the Steam root.</summary>
    public static string ToolsDir => Path.Combine(StateDir, AmethystToolPlan.ToolsDirectory);

    private string EffectiveStateDir => StateDirectoryOverride ?? StateDir;
    private string EffectiveManifestPath => Path.Combine(EffectiveStateDir, "installed.json");
    internal string EffectiveToolsDir => Path.Combine(EffectiveStateDir, AmethystToolPlan.ToolsDirectory);

    private string? SteamDir => steam.EffectivePath;
    internal ActiveBackend ActiveBackend => unlocker.ActiveBackend;

    private GithubRelease? _cachedLatest;

    /// <summary>Whether <see cref="_cachedLatest"/> came from an API mirror (see <see cref="GithubProxy.CameFromMirror"/>).
    /// Kept here, not on the DTO, which stays immutable.</summary>
    private bool _cachedLatestServedByMirror;

    /// <summary>How long the release lookup may take. Settable for tests only.</summary>
    internal TimeSpan StatusTimeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Test seams so install/update tests exercise real extraction and status without touching %AppData%, temp root, or real Steam.</summary>
    internal string? StateDirectoryOverride { get; init; }
    internal string? TempRootOverride { get; init; }
    internal Func<bool> IsSteamRunningCheck { get; init; } = SteamService.IsSteamRunning;

    private sealed class Manifest
    {
        /// <summary>Release tag the payload in the Steam root came from — what makes an update detectable.</summary>
        public string? Tag { get; set; }
        /// <summary>SHA-256 of the archive that produced it, so "which build is on disk" is answerable
        /// from this file alone when a user reports a problem.</summary>
        public string? ZipSha { get; set; }
        /// <summary>Backup folder the last install created, if any — surfaced so the user can find the
        /// files that were displaced.</summary>
        public string? BackupDirectory { get; set; }
    }

    private Manifest? ReadManifest() => ReadManifest(EffectiveManifestPath);

    /// <summary>Release tag of the engine this app installed, from the on-disk record; null if none.</summary>
    public string? InstalledTag => ReadManifest()?.Tag;

    private static Manifest? ReadManifest(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), JsonOpts)
                : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null; // absent or unreadable state is "unknown", never a failure to install
        }
    }

    private void WriteManifest(Manifest m) => WriteManifest(EffectiveManifestPath, m);

    private static void WriteManifest(string path, Manifest m)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(m));
    }

    /// <summary>Names present directly in the Steam root, for the pure policy to consult.</summary>
    private IReadOnlySet<string> SteamRootFiles()
    {
        if (SteamDir is not { } dir || !Directory.Exists(dir))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Network-free check: every payload file is present in the Steam root AND a Mode has not taken the
    /// proxy-DLL slot since.
    ///
    /// <para>
    /// <b>Why the slot is part of "installed".</b> Two of the four names are <c>dwmapi.dll</c> and
    /// <c>xinput1_4.dll</c>, which every Mode also writes. Installing BetterSteamTools over AmethystTool
    /// replaces exactly those two and leaves <c>AmethystTool.dll</c> and <c>amethysttool.toml</c> behind,
    /// so all four names are still present while none of the loaded bytes are AmethystTool's — and the
    /// card reported "up to date, v1.1.0" next to a BetterSteamTools card holding the ACTIVE badge. Name
    /// presence cannot tell those apart; the slot can, because only one backend ever holds it.
    /// </para>
    ///
    /// <para>
    /// <see cref="ActiveBackend.None"/> still counts as installed: nothing has claimed the slot, so the
    /// files in the root are the best evidence there is. Only a Mode actively owning it demotes this.
    /// </para>
    /// </summary>
    public virtual bool IsInstalledLocally() =>
        PayloadPresent()
        && ActiveBackendPolicy.StillOwnsItsFiles(unlocker.ActiveBackend, ActiveBackend.AmethystTool);

    /// <summary>The payload's few files probed by name. Listing the whole Steam root (thousands of entries on
    /// some installs) to ask about four names was the cost of every status read.</summary>
    private bool PayloadPresent() =>
        SteamDir is { } dir && AmethystToolPlan.PayloadFiles.All(name => File.Exists(Path.Combine(dir, name)));

    /// <summary>
    /// Whether AmethystTool currently owns the proxy-DLL slot — what the card's ACTIVE badge means.
    ///
    /// <para>
    /// Two conditions, and both are needed. The SELECTION is what makes it exclusive: it lives in the one
    /// string a Mode install also writes, so handing the slot to a Mode demotes this without anything
    /// having to notice. The FILES are what make it evidence rather than a claim: a payload deleted outside
    /// this app leaves a selection pointing at nothing, and a badge saying otherwise would be a guess.
    /// </para>
    /// </summary>
    public virtual bool IsActive => unlocker.ActiveBackend == ActiveBackend.AmethystTool && IsInstalledLocally();

    /// <summary>Where the last install put the files it displaced, or null if it displaced none or that
    /// folder is gone (see <see cref="LiveBackupDirectory"/>).</summary>
    public virtual string? LastBackupDirectory => LiveBackupDirectory(EffectiveManifestPath);

    /// <summary>
    /// The manifest's backup folder, if it still exists. Settings → Maintenance deletes exactly these folders
    /// (<see cref="Backups.BackupService"/>), and the Mode card kept saying "Backup: &lt;path&gt;" for a folder
    /// that was no longer there; a deleted one is now also dropped from the manifest. Only when its parent
    /// (the Steam root) is still present: a Steam library on an unplugged drive hides the folder without
    /// deleting it, and forgetting it then would lose the record for good, so that case is hidden but kept.
    /// </summary>
    internal static string? LiveBackupDirectory(string manifestPath)
    {
        if (ReadManifest(manifestPath) is not { BackupDirectory: { } dir } manifest) return null;
        if (Directory.Exists(dir)) return dir;
        if (!Directory.Exists(Path.GetDirectoryName(dir))) return null;

        manifest.BackupDirectory = null;
        try
        {
            WriteManifest(manifestPath, manifest);
            AppLog.Log($"amethysttool: backup folder {dir} no longer exists; dropped from the install record");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"amethysttool: could not drop the missing backup folder from the record: {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Whether Uninstall has something to work from — an install record, or the local state file that
    /// <see cref="BackfillRecordIfMissing"/> can turn into one. Gating the button on the record ALONE
    /// would disable it for everyone who installed before records existed, even though their removal is
    /// perfectly provable from this service's own manifest.
    ///
    /// <para>
    /// File presence directly, NOT <see cref="IsInstalledLocally"/>: that one now answers "does the card
    /// say installed?", which a Mode holding the slot deliberately makes false. This asks the different
    /// question "is there anything left to remove?", and installing a Mode over AmethystTool leaves
    /// <c>AmethystTool.dll</c> and <c>amethysttool.toml</c> in the root — exactly when the button must
    /// still work. Sharing the slot-aware check would have stranded those files with no way to remove
    /// them in-app. Claiming nothing unsafe: <see cref="BackfillRecordIfMissing"/> records only payload
    /// files actually found, and removal still skips any name a live install claims.
    /// </para>
    /// </summary>
    public virtual bool CanUninstall =>
        removal.HasRecordFor(PluginIds.AmethystTool)
        || (ReadManifest() is not null && PayloadPresent());

    // ── Denuvo Mode (Aliases) — [compatibility] denuvo_aliases in amethysttool.toml ──────────────

    /// <summary><c>&lt;Steam&gt;\amethysttool.toml</c>, or null when no Steam folder is known.</summary>
    private string? ConfigPath => SteamDir is { } dir ? Path.Combine(dir, AmethystToolConfig.FileName) : null;

    /// <summary>
    /// The switch as the config file has it: <see langword="null"/> when there is no
    /// <c>amethysttool.toml</c> to read (nothing installed, or it was deleted), which is what disables the
    /// toggle — there is nothing for it to write into.
    /// </summary>
    public virtual bool? ReadDenuvoAliases() =>
        ConfigPath is { } path ? ReadDenuvoAliases(path) : null;

    internal static bool? ReadDenuvoAliases(string configPath) =>
        ReadConfigText(configPath) is { } text ? AmethystToolConfig.ReadDenuvoAliases(text) : null;

    /// <summary>The config's text, or null when it is absent or unreadable — "not available", never "off".</summary>
    private static string? ReadConfigText(string configPath)
    {
        try
        {
            return File.Exists(configPath) ? Decode(File.ReadAllBytes(configPath)).Text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Turn AmethystTool v1.3.5's Denuvo compatibility mode on or off. When on, AmethystTool creates
    /// <c>OpenSteamTool.dll</c> / <c>opensteamtool.toml</c> aliases so the Denuvo (TokeerDRM) validator finds
    /// the names it looks for; this method only flips the config key, AmethystTool does the rest the next
    /// time Steam loads it.
    ///
    /// <para>
    /// Refuses rather than creating the file when <c>amethysttool.toml</c> is missing: a config holding only
    /// this key would replace every default the payload's own copy carries.
    /// </para>
    /// </summary>
    public virtual Task<(bool ok, string? error)> SetDenuvoAliasesAsync(bool enabled, CancellationToken ct = default) =>
        ConfigPath is { } path
            ? SetDenuvoAliasesAsync(path, enabled, ct)
            : Task.FromResult<(bool, string?)>((false, Resources.Strings.Plugin_Err_SteamNotFound));

    internal static Task<(bool ok, string? error)> SetDenuvoAliasesAsync(
        string configPath, bool enabled, CancellationToken ct = default) =>
        SetBoolAsync(configPath, AmethystToolConfig.Section, AmethystToolConfig.Key, enabled, ct);

    // ── [shadow] record / auto_migrate (engine v1.6.0+, preserved through v1.7.0+) ────────────────

    /// <summary>
    /// <c>[shadow] record</c> and <c>auto_migrate</c> as the config file has them, each with the engine's
    /// default when absent (off / on). <see langword="null"/> when there is no <c>amethysttool.toml</c>,
    /// which disables both switches exactly like <see cref="ReadDenuvoAliases()"/>.
    /// </summary>
    public virtual (bool Record, bool AutoMigrate)? ReadShadowSettings() =>
        ConfigPath is { } path ? ReadShadowSettings(path) : null;

    internal static (bool Record, bool AutoMigrate)? ReadShadowSettings(string configPath) =>
        ReadConfigText(configPath) is { } text
            ? (AmethystToolConfig.ReadShadowRecord(text), AmethystToolConfig.ReadShadowAutoMigrate(text))
            : null;

    /// <summary>Turn the fingerprint recorder on or off. Same guarantees as <see cref="SetDenuvoAliasesAsync(bool, CancellationToken)"/>.</summary>
    public virtual Task<(bool ok, string? error)> SetShadowRecordAsync(bool enabled, CancellationToken ct = default) =>
        SetConfigAsync(AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowRecordKey, enabled, ct);

    /// <summary>Turn runtime pattern migration on or off. Same guarantees as <see cref="SetDenuvoAliasesAsync(bool, CancellationToken)"/>.</summary>
    public virtual Task<(bool ok, string? error)> SetShadowAutoMigrateAsync(bool enabled, CancellationToken ct = default) =>
        SetConfigAsync(AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowAutoMigrateKey, enabled, ct);

    private Task<(bool ok, string? error)> SetConfigAsync(string section, string key, bool enabled, CancellationToken ct) =>
        ConfigPath is { } path
            ? SetBoolAsync(path, section, key, enabled, ct)
            : Task.FromResult<(bool, string?)>((false, Resources.Strings.Plugin_Err_SteamNotFound));

    /// <summary>
    /// One config write at a time. Each switch is a read-modify-write of the same file, so two switches
    /// clicked in quick succession would otherwise both read the old text and the second write would undo
    /// the first.
    /// </summary>
    private static readonly SemaphoreSlim ConfigWriteLock = new(1, 1);

    internal static async Task<(bool ok, string? error)> SetBoolAsync(
        string configPath, string section, string key, bool enabled, CancellationToken ct)
    {
        await ConfigWriteLock.WaitAsync(ct);
        try
        {
            return await SetBoolCoreAsync(configPath, section, key, enabled, ct);
        }
        finally
        {
            ConfigWriteLock.Release();
        }
    }

    private static Task<(bool ok, string? error)> SetBoolCoreAsync(
        string configPath, string section, string key, bool enabled, CancellationToken ct) =>
        EditConfigCoreAsync(configPath, section, key, enabled ? "true" : "false",
            text => AmethystToolConfig.SetBool(text, section, key, enabled), ct);

    // ── [log] level (1.11.0) ──

    /// <summary><c>[log] level</c> as the config has it; null when there is no config or no such key.</summary>
    public virtual string? ReadLogLevel() =>
        ConfigPath is { } path && ReadConfigText(path) is { } text ? AmethystToolConfig.ReadLogLevel(text) : null;

    /// <summary>Set <c>[log] level</c> to info, debug or trace. Same guarantees as the switches: one line changes,
    /// BOM / line endings / every other section stay, and a missing config is refused, never created.</summary>
    public virtual Task<(bool ok, string? error)> SetLogLevelAsync(string level, CancellationToken ct = default) =>
        ConfigPath is { } path
            ? SetLogLevelAsync(path, level, ct)
            : Task.FromResult<(bool, string?)>((false, Resources.Strings.Plugin_Err_SteamNotFound));

    internal static async Task<(bool ok, string? error)> SetLogLevelAsync(string configPath, string level, CancellationToken ct)
    {
        await ConfigWriteLock.WaitAsync(ct);
        try
        {
            return await EditConfigCoreAsync(configPath, AmethystToolConfig.LogSection, AmethystToolConfig.LogLevelKey,
                $"\"{level}\"", text => AmethystToolConfig.SetLogLevel(text, level), ct);
        }
        finally
        {
            ConfigWriteLock.Release();
        }
    }

    private static async Task<(bool ok, string? error)> EditConfigCoreAsync(
        string configPath, string section, string key, string shown, Func<string, string> edit, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(configPath))
                return (false, string.Format(Resources.Strings.Amethyst_Denuvo_NoConfig, AmethystToolConfig.FileName));

            var (text, bom) = Decode(await File.ReadAllBytesAsync(configPath, ct), strict: true);
            string updated = edit(text);
            if (updated == text) return (true, null); // already in that state: no write, no mtime bump

            byte[] bytes = [.. (bom ? Utf8Bom : []), .. new System.Text.UTF8Encoding(false).GetBytes(updated)];

            // Temp file + one rename: a crash mid-write must never leave AmethystTool a half-written config,
            // which it would refuse to load — taking the unlocker down with it.
            AtomicFile.WriteAllBytes(configPath, bytes);
            AppLog.Log($"amethysttool: [{section}] {key} = {shown}");
            return (true, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (System.Text.DecoderFallbackException)
        {
            // Rewriting would replace every non-UTF-8 byte with U+FFFD: refuse instead of corrupting the file.
            string message = $"{AmethystToolConfig.FileName} is not valid UTF-8; edit it by hand.";
            AppLog.Log($"amethysttool: could not set [{section}] {key}: {message}");
            return (false, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentOutOfRangeException)
        {
            AppLog.Log($"amethysttool: could not set [{section}] {key}: {ex.Message}");
            return (false, ex.Message);
        }
    }

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>UTF-8 text, plus whether the file opened with a BOM — kept on write, so the edit changes the
    /// one key and not the encoding of the whole file. <paramref name="strict"/> (before a rewrite) throws
    /// <see cref="System.Text.DecoderFallbackException"/> on a non-UTF-8 byte instead of decoding it to U+FFFD.</summary>
    private static (string Text, bool Bom) Decode(byte[] bytes, bool strict = false)
    {
        bool bom = bytes.AsSpan().StartsWith(Utf8Bom);
        return (new System.Text.UTF8Encoding(false, throwOnInvalidBytes: strict).GetString(bom ? bytes[3..] : bytes), bom);
    }

    public async Task<GithubRelease?> FetchLatestAsync(bool force, CancellationToken ct = default)
    {
        if (!force && _cachedLatest is not null) return _cachedLatest;

        string url =
            $"https://api.github.com/repos/{AppConfig.AmethystToolOwner}/{AppConfig.AmethystToolRepo}/releases/latest";
        // Bounded, unlike the 5-minute HttpClient timeout that suits the archive download: this call only
        // asks "what is the latest tag?", and a network that is connected but has no internet stalls
        // instead of refusing. The card waits on this answer, so a stall used to hold it on its defaults.
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(StatusTimeout);
        try
        {
            using var res = await gh.SendAsync(url, bounded.Token);
            // Covers rate limiting (403/429) as well as an unreachable host: both are "we don't know what
            // the latest release is", which the UI reports as offline rather than as a failed install.
            if (res is null || !res.IsSuccessStatusCode) return null;

            var rel = JsonSerializer.Deserialize<GithubRelease>(await res.Content.ReadAsStringAsync(ct), JsonOpts);
            if (rel is not null)
            {
                _cachedLatest = rel;
                _cachedLatestServedByMirror = GithubProxy.CameFromMirror(res);
            }
            return rel;
        }
        // Only the CALLER's cancellation propagates; our own timeout is "we don't know", same as a failure.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Raised with <see cref="AmethystToolStatus.UpdateAvailable"/> after every status check, whoever asked
    /// (the Mode card, the startup warm-up). Feeds the sidebar/tab update dot without a second request.
    /// Offline reports false: "could not check" never reads as "update available".
    /// </summary>
    public event Action<bool>? UpdateAvailabilityChanged;

    internal void ReportUpdateAvailability(bool available) => UpdateAvailabilityChanged?.Invoke(available);

    public virtual async Task<AmethystToolStatus> GetStatusAsync(bool force = false, CancellationToken ct = default)
    {
        bool installed = IsInstalledLocally();
        var manifest = ReadManifest();
        var latest = await FetchLatestAsync(force, ct);

        // A present install whose recorded tag is unknown (installed by hand, or state lost) counts as
        // updatable: re-running the install is the cheap way back to a known-good state, and it is safe
        // because it backs up whatever it replaces.
        var status = latest is null
            ? new AmethystToolStatus(installed, manifest?.Tag, null, UpdateAvailable: false, Offline: true)
            : new AmethystToolStatus(installed, manifest?.Tag, latest.TagName,
                UpdateAvailable: installed && !string.Equals(
                    BareVersion(manifest?.Tag), BareVersion(latest.TagName), StringComparison.OrdinalIgnoreCase),
                Offline: false);

        ReportUpdateAvailability(status.UpdateAvailable);
        return status;
    }

    /// <summary>
    /// Install or re-install AmethystTool into the Steam root. Idempotent: running it again on an
    /// up-to-date install replaces the same four files, preserving what was there first.
    /// </summary>
    public virtual async Task<(bool ok, string? error)> InstallAsync(
        IProgress<double?>? progress, CancellationToken ct = default)
    {
        if (SteamDir is not { } steamDir) return (false, Resources.Strings.Plugin_Err_SteamNotFound);

        var latest = await FetchLatestAsync(force: true, ct);
        if (latest is null) return (false, Resources.Strings.Settings_AmethystTool_OfflineDownloadError);

        if (FindArchiveAsset(latest) is not { } asset)
            return (false, string.Format(
                Resources.Strings.Amethyst_Err_MissingAsset, AppConfig.AmethystToolAssetPrefix + "*.zip"));

        string tmp = Path.Combine(
            TempRootOverride ?? Path.GetTempPath(),
            "luatools-amethyst-" + Guid.NewGuid().ToString("N"));
        string staged = Path.Combine(tmp, "extracted");
        Directory.CreateDirectory(staged);
        try
        {
            // Pinned to the repository, not merely to a GitHub host: the URL below comes from release JSON
            // that an API mirror may have served, and what it points at is copied next to steam.exe.
            // See GithubProxy.IsAssetUrlForRepo.
            // Local staging name is fixed: asset.Name is remote text (a mirror can make it "AmethystTool-..\..\x.zip")
            // and is only used for display below.
            string zipPath = Path.Combine(tmp, "amethysttool.zip");
            bool servedByMirror = _cachedLatestServedByMirror; // set by the FetchLatestAsync above

            // Fail-closed: for pinned v1.8.3, only the compiled SHA-256 passes; for other releases, a
            // well-formed digest that GitHub itself served is mandatory. Decided before the download, so a
            // refused release costs no bytes. See ResolveExpectedDigest and AssetIntegrity.
            string? expectedDigest = ResolveExpectedDigest(latest.TagName, asset, servedByMirror);
            if (expectedDigest is null)
            {
                if (servedByMirror)
                    AppLog.Log($"amethysttool: {latest.TagName} came from an API mirror and is not the pinned " +
                        $"{AppConfig.AmethystToolPinnedTag}; its mirror-supplied digest is not trusted");
                return (false, string.Format(Resources.Strings.Plugin_Err_VerifyFailed, asset.Name));
            }

            await gh.DownloadAssetAsync(asset.DownloadUrl, AppConfig.AmethystToolOwner,
                AppConfig.AmethystToolRepo, zipPath, progress, ct);

            // Held open for the whole verify → screen → extract sequence, so the bytes that were checked
            // are the bytes that get extracted. See AssetIntegrity.OpenPinned.
            using var pinned = AssetIntegrity.OpenPinned(zipPath);

            if (!AssetIntegrity.MatchesStream(pinned, expectedDigest))
                return (false, string.Format(Resources.Strings.Plugin_Err_VerifyFailed, asset.Name));
            string zipSha = expectedDigest;

            // Zip-slip, absolute paths, duplicate destinations and zip bombs — refused before extraction.
            // ApplicationCode profile: this archive is a compiled plugin, not a Steam manifest.
            if (FixAnalyzer.AnalyzeArchive(zipPath, staged, luaProfile: LuaScreeningProfile.ApplicationCode)
                is { Blocked: true } analysis)
                return (false, string.Format(Resources.Strings.Amethyst_Err_Archive, analysis.BlockReason));

            pinned.Position = 0;
            using (var archive = new ZipArchive(pinned, ZipArchiveMode.Read, leaveOpen: true))
            {
                if (FindSymlinkEntry(archive) is { } symlink)
                    return (false, string.Format(Resources.Strings.Amethyst_Err_Archive,
                        $"entry '{symlink}' is a symbolic link"));
                archive.ExtractToDirectory(staged);
            }
            FlattenStagedLayout(staged);

            var plan = AmethystToolPlan.Create(
                steamDir,
                staged,
                Directory.EnumerateFiles(staged, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName).OfType<string>(),
                SteamRootFiles(),
                DateTimeOffset.Now);

            if (plan.Rejection is { } rejection)
                return (false, string.Format(Resources.Strings.Amethyst_Err_Archive, rejection));

            // Disclose before anything leaves the temp folder. Cancelling here has cost nothing.
            if (!await notice.ReviewAsync(new DownloadReview(
                    AppConfig.AmethystToolOwner, AppConfig.AmethystToolRepo, latest.TagName,
                    asset.Name, zipSha,
                    FileCount: plan.Steps.Count + StagedTools(staged).Count,
                    ArchiveScreened: true), ct))
                return (false, Resources.Strings.Download_Notice_Cancelled);

            // The proxy DLLs are loaded by a running steam.exe and cannot be replaced under it.
            bool wasRunning = IsSteamRunningCheck();
            if (wasRunning)
            {
                steam.StopSteam();
                await Task.Delay(1200, ct); // let handles on the DLLs release after the shutdown
            }

            await ApplyPlanKeepingUserSettingsAsync(plan, Path.Combine(steamDir, AmethystToolConfig.FileName));

            // Deliberately AFTER ApplyPlan rather than in a finally: if a copy threw, the Steam root holds
            // a partial payload, and relaunching Steam onto a proxy DLL whose target is missing is worse
            // than leaving Steam closed with a failure reported. The backup folder still has the originals.
            if (wasRunning) steam.StartSteam();

            InstallTools(staged, EffectiveToolsDir);

            WriteManifest(new Manifest
            {
                Tag = latest.TagName,
                ZipSha = zipSha,
                BackupDirectory = plan.BackupDirectory,
            });

            // Record WHICH FILES were placed, not just which version. The private manifest above answers
            // "is there an update?"; only this one answers "what may be removed?", and uninstall works
            // from it rather than from the compiled-in name list — see PluginRemoval.
            //
            // RecordExclusive rather than Record: a Mode's entry can still list dwmapi.dll/xinput1_4.dll
            // from before this install overwrote them, and the bytes on disk are AmethystTool's now, so
            // that claim is stale. Recording and trimming in ONE write is what stops a failure between the
            // two halves from persisting a name both entries claim — which neither could then remove. A
            // name the Mode entry lists that the PAYLOAD never writes, e.g. OpenSteamTool.dll, is left
            // claimed exactly as it was; see InstallManifest.AbsorbFiles for why this trims instead of
            // folding. ApplyPlan has by now QUARANTINED that particular file into the backup folder, so
            // the Mode's claim on it names something no longer in the root — removal reports it Absent and
            // skips it, which is the honest outcome: it was moved aside, not deleted, and dropping the
            // claim would erase the only record that the Mode put it there.
            manifests.RecordExclusive(new InstalledPlugin(
                PluginIds.AmethystTool, latest.TagName, DateTimeOffset.Now,
                [.. plan.Steps.Select(step => new InstalledFile(
                    step.FileName, TryHash(step.DestinationPath)))]));

            // Take the proxy-DLL slot. The payload just overwrote dwmapi.dll and xinput1_4.dll, so whichever
            // Mode was active no longer owns what it placed — one assignment demotes it, which is what stops
            // the page showing two backends as ACTIVE at once. Deliberately AFTER the copy succeeded.
            unlocker.SelectAmethystTool();

            return (true, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return (false, ex.Message); }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp cleanup */ }
        }
    }

    /// <summary>
    /// The SHA-256 digest this release asset must match, or <see langword="null"/> to refuse it.
    /// For the pinned <see cref="AppConfig.AmethystToolPinnedTag"/> / <see cref="AppConfig.AmethystToolPinnedAssetName"/>,
    /// the compiled-in constant ALWAYS wins over whatever digest the release JSON reported. The tag is
    /// compared without its <c>v</c> prefix, so a mirror re-tagging the release "1.8.3" still hits the pin.
    /// Any other release takes the digest GitHub published — but only when GitHub itself served the JSON.
    /// When <paramref name="servedByMirror"/>, that digest is the mirror's word about bytes the mirror may
    /// also be serving, so it vouches for nothing and the release is refused.
    /// </summary>
    internal static string? ResolveExpectedDigest(string? tagName, GithubAsset asset, bool servedByMirror)
    {
        if (string.Equals(BareVersion(tagName), BareVersion(AppConfig.AmethystToolPinnedTag), StringComparison.OrdinalIgnoreCase)
            || string.Equals(asset.Name, AppConfig.AmethystToolPinnedAssetName, StringComparison.OrdinalIgnoreCase))
            return AssetIntegrity.ParseDigest(AppConfig.AmethystToolPinnedSha256);

        return servedByMirror ? null : AssetIntegrity.ParseDigest(asset.Digest);
    }

    private static string? BareVersion(string? tag) => tag?.Trim().TrimStart('v', 'V');

    /// <summary>Returns the first ZIP entry flagged with Unix symlink mode (<c>S_IFLNK</c>), or null.</summary>
    internal static string? FindSymlinkEntry(ZipArchive archive)
    {
        const uint UnixFileTypeMask = 0xF000;
        const uint UnixSymlinkType = 0xA000;
        foreach (var entry in archive.Entries)
        {
            uint mode = (uint)entry.ExternalAttributes >> 16;
            if ((mode & UnixFileTypeMask) == UnixSymlinkType)
                return entry.FullName;
        }
        return null;
    }

    /// <summary>
    /// The switches carried across an update, each with the engine's default. The payload's amethysttool.toml
    /// replaces the one on disk, so without the carry every update would silently put them back:
    /// Denuvo Mode off, and — engine v1.6.0+ / v1.7.0 — <c>[shadow] record</c> off (whose toggle must survive
    /// engine updates) and <c>[shadow] auto_migrate</c> on (with no fingerprints when <c>record</c> is off).
    /// </summary>
    private static readonly (string Section, string Key, bool Default)[] CarriedSettings =
    [
        (AmethystToolConfig.Section, AmethystToolConfig.Key, false),
        (AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowRecordKey, false),
        (AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowAutoMigrateKey, true),
    ];

    /// <summary>
    /// <see cref="ApplyPlan"/>, carrying across every <see cref="CarriedSettings"/> entry the user had moved
    /// off its default. A setting left at its default takes the payload's value, so a new release can still
    /// change it. Best effort: a failure leaves the payload's value and the card re-reads the file afterwards.
    /// </summary>
    internal static async Task ApplyPlanKeepingUserSettingsAsync(AmethystInstallPlan plan, string configPath)
    {
        // Held across read → replace → carry, so a switch write cannot land between them and be lost.
        // SetBoolCoreAsync, not SetBoolAsync, inside: SemaphoreSlim is not reentrant.
        await ConfigWriteLock.WaitAsync(CancellationToken.None);
        try
        {
            string before = ReadConfigText(configPath) ?? "";
            var carried = CarriedSettings
                .Where(s => AmethystToolConfig.ReadBool(before, s.Section, s.Key, s.Default) != s.Default)
                .ToList();

            ApplyPlan(plan);

            foreach (var (section, key, defaultValue) in carried)
                // Not cancellable: the files are already placed, and a cancel here would skip the Steam restart.
                await SetBoolCoreAsync(configPath, section, key, !defaultValue, CancellationToken.None);
        }
        finally
        {
            ConfigWriteLock.Release();
        }
    }

    /// <summary>
    /// Carry out a plan: every displaced file is moved into the backup folder BEFORE its replacement is
    /// written, so an interrupted install never leaves a destination with neither the old nor a complete
    /// new file.
    /// </summary>
    /// <remarks>
    /// <c>amethysttool.toml</c> is part of the payload and is replaced like the rest. That does reset a
    /// hand-edited config, which is precisely why the backup is unconditional: the previous file is intact
    /// in the backup folder and the UI says where. Skipping it instead would leave a config from an old
    /// release driving a new DLL, which is the harder failure to diagnose.
    /// </remarks>
    internal static void ApplyPlan(AmethystInstallPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Rejected) throw new InvalidOperationException("Refusing to apply a rejected plan.");

        if (plan.BackupDirectory is { } backupDir) Directory.CreateDirectory(backupDir);

        // Before the payload, not after: OpenSteamTool.dll is the displaced backend's engine, and the
        // point is that steam.exe never comes back up with it and AmethystTool.dll both in the root. A
        // move, so switching back finds it in the folder the card names.
        foreach (var quarantined in plan.Quarantine)
            if (File.Exists(quarantined.SourcePath))
                File.Move(quarantined.SourcePath, quarantined.BackupPath, overwrite: true);

        foreach (var step in plan.Steps)
        {
            if (step.BackupPath is { } backup && File.Exists(step.DestinationPath))
                File.Move(step.DestinationPath, backup, overwrite: true);

            File.Copy(step.SourcePath, step.DestinationPath, overwrite: true);
        }
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    /// <summary>The allow-listed CLIs present under <c>tools\</c> in the staging folder, skipping symlinks/reparse points.</summary>
    private static List<string> StagedTools(string staged)
    {
        if (!FixAnalyzer.IsContained(staged, AmethystToolPlan.ToolsDirectory, out string toolsSubdir)
            || !Directory.Exists(toolsSubdir)
            || IsReparsePoint(toolsSubdir))
            return [];

        var list = new List<string>();
        foreach (string name in AmethystToolPlan.ToolFiles)
        {
            string rel = Path.Combine(AmethystToolPlan.ToolsDirectory, name);
            if (FixAnalyzer.IsContained(staged, rel, out string source)
                && File.Exists(source)
                && !IsReparsePoint(source))
                list.Add(source);
        }
        return list;
    }

    /// <summary>
    /// Copy the release's maintenance CLIs out of the staging folder before it is deleted. Only the names in
    /// <see cref="AmethystToolPlan.ToolFiles"/>, from the already verified and screened archive. Best effort:
    /// the engine is installed by now, and a missing CLI must not turn that into a reported failure.
    ///
    /// <para>
    /// The new set is built in a sibling folder and swapped in with two renames. Deleting the old folder in
    /// place could fail halfway on a CLI that is still running and leave a mix of both releases; a rename of
    /// the folder fails as a whole instead, so the previous set stays intact and the next install retries.
    /// A CLI an older release shipped and this one dropped goes away with the retired folder.
    /// </para>
    /// </summary>
    /// <returns>The names now in <paramref name="toolsDir"/>; empty when the previous set was kept.</returns>
    internal static IReadOnlyList<string> InstallTools(string staged, string toolsDir)
    {
        string incoming = toolsDir + ".new";
        string retired = toolsDir + ".old";
        var copied = new List<string>();
        bool swapped = false;
        try
        {
            // A crash between the two renames leaves the only copy of the previous set in tools.old.
            TryRestore(retired, toolsDir);
            DeleteDirectoryIfExists(incoming); // leftovers of an interrupted run
            DeleteDirectoryIfExists(retired);
            Directory.CreateDirectory(incoming);
            foreach (string source in StagedTools(staged))
            {
                string name = Path.GetFileName(source);
                File.Copy(source, Path.Combine(incoming, name));
                copied.Add(name);
            }

            if (Directory.Exists(toolsDir)) Directory.Move(toolsDir, retired);
            if (copied.Count > 0) Directory.Move(incoming, toolsDir);
            swapped = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"amethysttool: could not replace the release CLIs, previous set kept: {ex.Message}");
            TryRestore(retired, toolsDir);
            copied.Clear();
        }

        // Best effort. tools.old is kept while it is the only copy (a failed restore); the next run restores it.
        try
        {
            DeleteDirectoryIfExists(incoming);
            if (swapped || Directory.Exists(toolsDir)) DeleteDirectoryIfExists(retired);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"amethysttool: could not clean up the CLI staging folders: {ex.Message}");
        }

        if (copied.Count > 0) AppLog.Log($"amethysttool: CLIs kept in {toolsDir}: {string.Join(", ", copied)}");
        return copied;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        // A junction is removed as a link; Directory.Delete does not follow it into its target.
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    /// <summary>Puts the retired set back if the swap moved it away but could not finish.</summary>
    private static void TryRestore(string retired, string toolsDir)
    {
        try
        {
            if (!Directory.Exists(toolsDir) && Directory.Exists(retired)) Directory.Move(retired, toolsDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"amethysttool: could not restore the previous CLIs: {ex.Message}");
        }
    }

    /// <summary>
    /// The release archive puts its files at the root, but a zip built with a wrapping folder is a normal
    /// packaging accident. When extraction produced exactly one directory and no files, treat that
    /// directory's contents as the payload. Only one level is unwrapped, and only from a folder the
    /// already-screened archive produced. Subfolders come up too, so <c>tools\</c> survives the unwrap.
    /// </summary>
    internal static void FlattenStagedLayout(string staged)
    {
        var files = Directory.GetFiles(staged, "*", SearchOption.TopDirectoryOnly);
        var dirs = Directory.GetDirectories(staged);
        if (files.Length > 0 || dirs.Length != 1) return;

        foreach (string file in Directory.GetFiles(dirs[0], "*", SearchOption.TopDirectoryOnly))
            File.Move(file, Path.Combine(staged, Path.GetFileName(file)), overwrite: true);

        foreach (string sub in Directory.GetDirectories(dirs[0]))
        {
            string target = Path.Combine(staged, Path.GetFileName(sub));
            if (!Directory.Exists(target)) Directory.Move(sub, target);
        }
    }

    /// <summary>
    /// The one asset an install may take: "<c>AmethystTool-*.zip</c>". Matching by prefix keeps a new
    /// release installable without an app rebuild while still refusing every other asset the release
    /// carries (the loose AmethystTool.dll, for instance, which is published for manual installs).
    /// </summary>
    private static GithubAsset? FindArchiveAsset(GithubRelease release) =>
        release.Assets.FirstOrDefault(a =>
            a.Name.StartsWith(AppConfig.AmethystToolAssetPrefix, StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Remove AmethystTool's files from the Steam root, working from the install record.
    ///
    /// <para>
    /// Delegates the whole thing to <see cref="PluginRemovalService"/> rather than deleting the four names
    /// this service knows about. Two of them — <c>dwmapi.dll</c> and <c>xinput1_4.dll</c> — are also placed
    /// by the Mode page's unlockers, so "remove what AmethystTool installs" and "remove what AmethystTool
    /// installed" are different sets, and only the second one is safe.
    /// </para>
    /// </summary>
    public async Task<PluginRemovalOutcome> UninstallAsync(CancellationToken ct = default)
    {
        BackfillRecordIfMissing();
        var outcome = await removal.RemoveAsync(PluginIds.AmethystTool, stopSteam: true, ct);

        // Drop the version record too, so the page stops reporting a tag for something no longer there.
        // Only on a real removal: a failure leaves the files in place, and the record must keep matching.
        if (!outcome.Failed && !outcome.NothingRecorded)
        {
            ClearManifest();

            // Release the slot, mirroring ModeRemovalService: leaving it held would show an ACTIVE badge
            // for an install that is gone. Guarded because a Mode may have taken the slot since — clearing
            // it then would deselect a Mode this removal never touched.
            if (unlocker.ActiveBackend == ActiveBackend.AmethystTool) unlocker.ClearSelectedMode();
        }

        return outcome;
    }

    /// <summary>
    /// Write an install record for a copy installed before records existed, so Uninstall works for it.
    ///
    /// <para>
    /// Gated on this service's OWN manifest being present, which is the evidence that matters: that file
    /// only exists because this app ran an install here. Without it the payload names alone prove nothing —
    /// <c>dwmapi.dll</c> and <c>xinput1_4.dll</c> belong to whoever put them there, and claiming them on a
    /// hunch is exactly how an uninstall breaks another tool. The shared-file check still applies on top,
    /// so a name an active Mode needs is kept even when it is back-filled here.
    /// </para>
    /// </summary>
    private void BackfillRecordIfMissing()
    {
        if (SteamDir is not { } steamDir) return;
        if (manifests.Load().Get(PluginIds.AmethystTool) is { Files.Count: > 0 }) return;
        if (ReadManifest() is not { } local) return; // no evidence this app installed it

        var present = SteamRootFiles();
        var files = AmethystToolPlan.PayloadFiles
            .Where(present.Contains)
            .Select(name => new InstalledFile(name, TryHash(Path.Combine(steamDir, name))))
            .ToList();

        // Record, NOT RecordExclusive — the one write in this app that must stay non-exclusive, so nobody
        // "uniformises" it later. Every other site records files it just wrote itself, which is what makes
        // its claim on them exclusive by construction. This one records files it merely FOUND, on evidence
        // (this service's own manifest) that says an install happened here, not that these exact bytes are
        // still AmethystTool's. A Mode installed over it afterwards owns dwmapi.dll/xinput1_4.dll, and
        // absorbing would strip the entry that can actually verify them.
        if (files.Count > 0)
            manifests.Record(new InstalledPlugin(
                PluginIds.AmethystTool, local.Tag, DateTimeOffset.Now, files));
    }

    private void ClearManifest()
    {
        try { if (File.Exists(EffectiveManifestPath)) File.Delete(EffectiveManifestPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* best effort */ }
        try { if (Directory.Exists(EffectiveToolsDir)) Directory.Delete(EffectiveToolsDir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>SHA-256 of a just-placed file, or null if it cannot be read. Recorded for diagnosis only,
    /// so an unreadable file costs a field rather than the whole install record.</summary>
    private static string? TryHash(string path)
    {
        try { return AssetIntegrity.Sha256OfFile(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
