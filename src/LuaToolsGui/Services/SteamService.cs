using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace LuaToolsGui.Services;

/// <summary>
/// Resolves the Steam install location: auto-detected from the registry, or a user override.
/// Detection confirms the folder actually contains steam.exe.
/// </summary>
public class SteamService(SettingsService settings)
{
    // Known 64-bit Steam registry locations, in priority order.
    private static readonly (RegistryHive Hive, RegistryView View, string SubKey, string Value)[] RegistryLocations =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "SteamPath"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"),
    ];

    /// <summary>
    /// Remembered result of <see cref="DetectFromRegistry"/>. Detection opens up to three registry keys
    /// and stats a file, and it was being redone on EVERY read of a Steam path.
    ///
    /// <para>
    /// That is not a rare call. <c>StPlugInDir</c> and <c>EffectivePath</c> are read from 28 places, and
    /// the ones that matter are per-game: refreshing the Depots list resolves a path once per title, so a
    /// 200-game library did roughly six hundred registry opens to answer a question whose answer is the
    /// same every time. Steam does not move while the app is running.
    /// </para>
    ///
    /// <para>
    /// Not locked. Two threads racing both compute the same value and the reference assignment is atomic,
    /// so the worst case is one wasted detection — cheaper than serialising every path read behind a lock.
    /// </para>
    /// </summary>
    private string? _detected;

    /// <summary>Steam path detected from the registry (confirmed via steam.exe), or null.</summary>
    public string? AutoDetectedPath
    {
        get
        {
            // Revalidated, not blindly trusted: the cache is only reused while it still points at a real
            // steam.exe, so an install that is moved or removed mid-session is picked up on the next read
            // instead of pinning the app to a path that no longer exists. A null is never cached — that is
            // the "Steam not installed yet" case, and it must notice an install appearing.
            if (_detected is { } cached && File.Exists(SteamExePathFor(cached))) return cached;

            return _detected = DetectFromRegistry();
        }
    }

    /// <summary>The effective path: user override if set, otherwise the auto-detected one.</summary>
    public string? EffectivePath
    {
        get
        {
            string? overridePath = settings.SteamPathOverride;
            return !string.IsNullOrWhiteSpace(overridePath) ? Normalize(overridePath) : AutoDetectedPath;
        }
    }

    public bool IsOverridden => !string.IsNullOrWhiteSpace(settings.SteamPathOverride);

    /// <summary>True when the effective path exists and contains steam.exe.</summary>
    public bool IsValid => EffectivePath is not null && File.Exists(SteamExePathFor(EffectivePath));

    public static string SteamExePathFor(string steamPath) => Path.Combine(steamPath, "steam.exe");

    /// <summary>Full path to config\stplug-in, or null if Steam isn't located.</summary>
    public string? StPlugInDir =>
        EffectivePath is { } p ? Path.Combine(p, "config", "stplug-in") : null;

    /// <summary>
    /// Full path to depotcache (where .manifest files go), or null if Steam isn't located.
    /// </summary>
    /// <remarks>
    /// This is <c>&lt;Steam&gt;\depotcache</c>, a SIBLING of steamapps — NOT <c>config\depotcache</c>.
    /// Only stplug-in lives under config; that folder is SteamTools'. depotcache is Steam's own, and
    /// Steam builds the path as <c>%s/depotcache/%d_%llu.manifest</c> off the install root (the literal
    /// is in steamclient64.dll, listed beside /common, /downloading, /temp and /workshop).
    ///
    /// This was wrong until 1.7.3 and it silently broke downloads: a manifest written to
    /// config\depotcache is invisible to Steam, so a pinned depot resolves to nothing and the download
    /// never starts, with no error anywhere. Measured upstream on a real install — of 2,314 files in
    /// config\depotcache, 2,313 were byte-identical copies of the real depotcache with mtimes preserved
    /// (a stale one-off mirror), and the single file that was ONLY there was the manifest for the one
    /// app that would not download. Meanwhile 394 manifests Steam had fetched itself existed only in the
    /// real folder. So the read side was as wrong as the write side: cache hits on files Steam cannot
    /// see, cache misses on files it already has.
    /// </remarks>
    public string? DepotCacheDir =>
        EffectivePath is { } p ? Path.Combine(p, "depotcache") : null;

    /// <summary>
    /// The old, wrong location. Read-only fallback so manifests already sitting there still count as
    /// cached instead of every install re-fetching its whole depot list once. Never written to.
    /// </summary>
    public string? LegacyDepotCacheDir =>
        EffectivePath is { } p ? Path.Combine(p, "config", "depotcache") : null;

    /// <summary>Open a store/steam URL or file path with the shell (browser, Steam client, Explorer).</summary>
    public static void OpenUrl(string url) =>
        Process.Start(ShellOpenStartInfo(url));

    // A child started without WorkingDirectory inherits ours, which is the Velopack install folder. A
    // steam:// URL launches steam.exe when Steam is closed, and Steam holds that directory for as long as it
    // runs, so the updater and the uninstaller cannot replace or remove the folder (upstream e2f3c79).
    internal static ProcessStartInfo ShellOpenStartInfo(string url) =>
        new(url) { UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory };

    /// <summary>steam.exe started from its own folder, never from ours. See <see cref="ShellOpenStartInfo"/>.</summary>
    internal static ProcessStartInfo SteamStartInfo(string exe, string steamRoot) =>
        new(exe) { UseShellExecute = true, WorkingDirectory = steamRoot };

    /// <summary>Open Explorer with the given file selected. A new explorer.exe (no shell running, or folders in a
    /// separate process) must not hold our folder either, so it gets the same neutral working directory.</summary>
    public static void RevealInExplorer(string filePath) =>
        Process.Start(ExplorerStartInfo($"/select,\"{filePath}\""))?.Dispose();

    /// <summary>Open Explorer inside the given folder, which the caller has checked exists. Always quoted:
    /// Explorer treats a comma as a separator, and a Windows path can't contain a quote.</summary>
    public static void OpenFolder(string folderPath) =>
        Process.Start(ExplorerStartInfo($"\"{folderPath}\""))?.Dispose();

    /// <summary>Explorer by full path (it lives in the Windows folder, not System32): a bare name is searched in
    /// the app folder and the working directory first.</summary>
    internal static ProcessStartInfo ExplorerStartInfo(string arguments) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments)
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
        };

    /// <summary>Kill any running steam.exe (and its tree) and wait for it to exit. Safe to call when
    /// Steam isn't running. Use before changing Steam's files so they aren't locked.</summary>
    /// <summary>True while a Steam client process is running — appinfo.vdf can't be edited under it.</summary>
    public static bool IsSteamRunning()
    {
        var procs = Process.GetProcessesByName("steam");
        try { return procs.Length > 0; }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    /// <summary>Adapts a real <see cref="Process"/> to the seam the shutdown policy is written against.
    /// <c>Kill(entireProcessTree)</c> matters: Steam spawns helpers that keep its files open, and killing
    /// only the parent leaves them behind.</summary>
    private sealed class SteamProcess(Process process) : ISteamProcess, IDisposable
    {
        public bool HasExited => process.HasExited;
        public bool WaitForExit(TimeSpan timeout) => process.WaitForExit((int)timeout.TotalMilliseconds);
        public void Kill() => process.Kill(entireProcessTree: true);
        public void Dispose() => process.Dispose();
    }

    /// <summary>
    /// Steam's own clean-exit command.
    ///
    /// <para>
    /// NOT <c>CloseMainWindow</c>. Closing Steam's window minimises it to the tray by default, so the
    /// process survives with every file still open — the graceful path would always appear to fail and
    /// the user would be asked to force-kill a Steam that was behaving normally. <c>-shutdown</c> asks the
    /// running client to exit, which is the flush-and-quit this whole path exists to get.
    /// </para>
    /// </summary>
    private void RequestSteamShutdown()
    {
        if (EffectivePath is not { } path) return;
        string exe = SteamExePathFor(path);
        if (!File.Exists(exe)) return;

        using var _ = Process.Start(new ProcessStartInfo(exe, "-shutdown")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    /// <summary>
    /// Stop Steam, asking before forcing.
    ///
    /// <para>
    /// This used to go straight to <c>Kill(entireProcessTree: true)</c>. Terminating the Steam client
    /// denies it the chance to flush its config, which is what produces the "Steam did not shut down
    /// correctly" scan on the next launch — so it is now the fallback rather than the opening move. The
    /// behaviour callers depended on is unchanged by default: with <paramref name="allowKill"/> true this
    /// still guarantees Steam is down, it just gets there politely when it can.
    /// </para>
    /// </summary>
    /// <param name="allowKill">False turns this advisory: Steam is ASKED to close and the result reports
    /// <see cref="SteamStopOutcome.StillRunning"/> if it refuses, instead of forcing. That is what lets
    /// the startup flow put the choice to the user rather than terminating their session unannounced.</param>
    /// <param name="grace">How long Steam gets to close itself.</param>
    public SteamStopOutcome StopSteamGraceful(bool allowKill = true, TimeSpan? grace = null)
    {
        var processes = Process.GetProcessesByName("steam");
        var wrapped = processes.Select(p => new SteamProcess(p)).ToList();
        try
        {
            var outcome = SteamShutdown.Stop(
                wrapped, RequestSteamShutdown, allowKill, grace ?? SteamShutdown.DefaultGrace);
            if (outcome != SteamStopOutcome.StillRunning) LaunchedPid = null;
            return outcome;
        }
        finally
        {
            foreach (var p in wrapped) p.Dispose();
        }
    }

    /// <summary>Stop Steam, forcing if it will not close. Kept as the shape every existing caller uses —
    /// installers and mode switches are about to rewrite files Steam holds open, so for them "Steam is
    /// down" is not negotiable.</summary>
    public void StopSteam() => StopSteamGraceful(allowKill: true);

    /// <summary>Launch Steam from the effective path. Returns false if it can't be located/launched.</summary>
    public bool StartSteam()
    {
        string? path = EffectivePath;
        if (path is null) return false;
        string exe = SteamExePathFor(path);
        if (!File.Exists(exe)) return false;

        try
        {
            bool wasRunning = IsSteamRunning();
            using var started = Process.Start(SteamStartInfo(exe, path));
            // Recorded only AFTER the launch held: a poke at an already-running Steam, or a stub that dies
            // at once, is not a Steam this app owns. The tray "Exit" closes Steam only for one it started.
            if (!wasRunning && started is not null && !started.WaitForExit(500)) LaunchedPid = started.Id;
            return true;
        }
        catch { return false; }
    }

    /// <summary>PID of the steam.exe THIS session successfully launched (cleared when Steam is stopped by
    /// us). Never persisted.</summary>
    public static int? LaunchedPid { get; private set; }

    /// <summary>True once THIS session launched a Steam. Not proof it is still the one running — the tray
    /// gate uses <see cref="SteamRunningIsTheOneWeLaunched"/>.</summary>
    public static bool LaunchedByUs => LaunchedPid is not null;

    /// <summary>The tray "Exit" gate: a Steam is running AND it is the process we launched. A Steam the
    /// user closed from inside Steam and reopened by hand has a different PID, so it is left alone.</summary>
    public static bool SteamRunningIsTheOneWeLaunched()
    {
        var procs = Process.GetProcessesByName("steam");
        try { return IsLaunchedSteam(LaunchedPid, procs.Select(p => p.Id)); }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    internal static bool IsLaunchedSteam(int? launchedPid, IEnumerable<int> runningPids) =>
        launchedPid is { } pid && runningPids.Contains(pid);

    /// <summary>
    /// Kill any running steam.exe and relaunch it from the effective path. lua changes only take
    /// effect after a Steam restart. Returns false if Steam can't be located/launched.
    /// Every restart (app button, store-page bridge, post-install on Fixes) shares one gate: a second one while
    /// the first is still stopping Steam would launch Steam twice or kill the instance the first just started.
    /// A request made while one runs is skipped and returns false (not restarted by this call).
    /// </summary>
    public bool RestartSteam()
    {
        if (Interlocked.Exchange(ref _restartInFlight, 1) == 1)
        {
            AppLog.Log("Steam restart skipped: another restart is still running");
            return false;
        }
        try
        {
            return StopAndStartSteam();
        }
        finally
        {
            Volatile.Write(ref _restartInFlight, 0);
        }
    }

    private bool StopAndStartSteam()
    {
        StopSteam();
        return StartSteam();
    }

    private int _restartInFlight;

    /// <summary>Test seam: what <see cref="RestartSteamAsync"/> runs in place of <see cref="RestartSteam"/>.</summary>
    internal Func<bool>? RestartOverride { get; set; }

    /// <summary>
    /// <see cref="RestartSteam"/> off the calling thread. Stopping Steam waits for it to exit, which on the UI
    /// thread froze the window for seconds. A request made while one is still running is dropped and returns
    /// null (one restart is already under way); otherwise whether Steam was relaunched. Never throws.
    /// </summary>
    public async Task<bool?> RestartSteamAsync()
    {
        if (Interlocked.Exchange(ref _restartInFlight, 1) == 1) return null;
        try
        {
            return await Task.Run(RestartOverride ?? StopAndStartSteam); // the gate is already held here
        }
        catch (Exception ex)
        {
            AppLog.Log($"Steam restart failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            Volatile.Write(ref _restartInFlight, 0);
        }
    }

    /// <summary>
    /// <see cref="RestartSteam"/> for restarts nobody asked for (the post-install one on the Fixes page).
    /// Skipped while a game is running: Steam refuses <c>-shutdown</c> then, and the forced fallback is
    /// <c>Kill(entireProcessTree)</c> — which takes the game, a child of steam.exe, down with it, unsaved
    /// progress included. False means "not restarted", so the caller shows its "restart Steam" hint.
    /// </summary>
    public bool RestartSteamUnlessGameRunning()
    {
        if (IsGameRunning())
        {
            AppLog.Log("Steam restart skipped: a game is running");
            return false;
        }
        return RestartSteam();
    }

    /// <summary>
    /// Steam's own "a game is up" flag, trusted only while steam.exe is alive: Steam clears
    /// <c>RunningAppID</c> on a clean exit, but a hard crash leaves the last id behind, and that stale value
    /// must not block restarts forever. The process probe is lazy — it only runs when the flag is set.
    /// </summary>
    internal static bool IsGameRunning(int? runningAppId, Func<bool> isSteamAlive) =>
        runningAppId > 0 && isSteamAlive();

    /// <summary>True while Steam reports a running game and steam.exe is alive.</summary>
    public static bool IsGameRunning() => IsGameRunning(ReadRunningAppId(), IsSteamRunning);

    /// <summary>True when Steam reports <paramref name="appId"/> is the active running app and steam.exe is alive.</summary>
    internal static bool IsAppRunning(long appId, int? runningAppId, Func<bool> isSteamAlive) =>
        appId > 0 && runningAppId is > 0 && unchecked((uint)runningAppId.Value) == appId && isSteamAlive();

    /// <summary>True while Steam reports <paramref name="appId"/> is running and steam.exe is alive.</summary>
    public static bool IsAppRunning(long appId) =>
        IsAppRunning(appId, ReadRunningAppId(), IsSteamRunning);

    internal static int? ReadRunningAppId()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("RunningAppID") as int?;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static string? DetectFromRegistry()
    {
        foreach (var (hive, view, subKey, value) in RegistryLocations)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue(value) is not string raw || string.IsNullOrWhiteSpace(raw)) continue;

                string path = Normalize(raw);
                if (File.Exists(SteamExePathFor(path))) return path;
            }
            catch
            {
                // Inaccessible key — try the next one
            }
        }
        return null;
    }

    /// <summary>Registry values vary (forward vs back slashes, casing) — canonicalize to a Windows path.</summary>
    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path.Trim().Replace('/', '\\')); }
        catch { return path.Trim().Replace('/', '\\'); }
    }
}
