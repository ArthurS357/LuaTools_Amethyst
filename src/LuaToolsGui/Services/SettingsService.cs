using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LuaToolsGui.Services;

public class AppSettings
{
    public string? SteamPathOverride { get; set; }

    // ── Unlocker mode (Mode page) — user's chosen backend ────────────
    public string? SelectedMode { get; set; }                  // "SteamTools" | "OpenSteamTools"

    // ── Install behavior ─────────────────────────────────────────────
    // When true (default), installs comment out setManifestid() lines and skip copying .manifest
    // files, so games aren't pinned to a version and Steam keeps them updated. Nullable so we can
    // tell "never set" (→ default ON) from an explicit user choice.
    public bool? AutoUpdateApps { get; set; }

    // Config Guard vaccine. The feature that read this (uploading Steam decryption keys over plain HTTP) was
    // removed, but upstream LuaTools treats an ABSENT key as true. Get-only, so it is always written as false
    // and a "DonateKeys": true read from disk is ignored: nothing has to remember to stamp it.
    public bool DonateKeys => false;

    // Cloudflare DNS-over-HTTPS fallback mode (Auto | Always | Never) for allowlisted hosts in AppConfig.
    // Nullable so "never set" (→ default Auto) is distinguishable from an explicit choice.
    [JsonConverter(typeof(DnsModeJsonConverter))]
    public DnsMode? DnsMode { get; set; }

    // The user closed the "installed games with no fix" InfoBar on the Fixes tab. Nullable: absent in every
    // settings.json written before 1.8.3, which reads as "not dismissed" (banner shown), so no migration.
    public bool? FixesOrphanBannerDismissed { get; set; }

    // Local AmethystTool x Steam health scan (1.10.2): show the completion pop-up on startup even when
    // every check is healthy. Nullable so "never set" (→ default OFF, pop up only on Steam updates or
    // failures to avoid alert fatigue) is distinguishable from an explicit choice.
    public bool? HealthScanShowPopupWhenHealthy { get; set; }

    // Manage-page results-per-page. 0 = "All" (single infinite scroll). Nullable so "never set"
    // (→ default 24) is distinguishable from an explicit choice.
    public int? ManagePageSize { get; set; }

    // Folder the save-backup zips are written to. Null = %AppData%\LuaToolsAmethyst\SaveBackups.
    public string? SaveBackupFolder { get; set; }

    // Manifest backup (Settings → Manifest backup). Mode is stored as its NAME and parsed leniently: an
    // unknown value must read as "Disabled", never fail the whole settings.json load. Null = Disabled, which
    // is also what every settings.json written before this feature means. Folder is used only when the mode
    // is on and it passes ManifestBackupPolicy.IsAcceptableDestination (re-checked on every use).
    public string? ManifestBackupMode { get; set; }
    public string? ManifestBackupFolder { get; set; }

    // Read-only custom package source (1.9.5): a folder the user's own sync client keeps (shared vault or loose zips).
    // Never written; re-validated on every use (ManifestBackupService.IsAcceptableCustomSource).
    public string? CustomSourceDirectory { get; set; }

    // Save folders the user registered by hand, per appid. Together with the known Windows roots these are
    // the only places a save restore may write to.
    public Dictionary<long, List<string>>? CustomSaveFolders { get; set; }

    // Fixes-page results-per-page. 0 = "All" (single infinite scroll). Nullable so "never set"
    // (→ default 24) is distinguishable from an explicit choice.
    public int? FixesPageSize { get; set; }

    // Builds-page game-list results-per-page. 0 = "All". Kept separate from ManagePageSize — the Builds
    // list is a narrow sidebar, so a size that suits the Manage grid rarely suits both.
    public int? BuildsPageSize { get; set; }

    // Per-panel layout mode ("Grid" | "List"). Null = Grid (default). Any unknown/garbled *string* falls
    // back to Grid on read; a non-string JSON token fails the whole file like any other type mismatch.
    public string? ManageViewMode { get; set; }
    public string? DepotsViewMode { get; set; }
    public string? FixesViewMode { get; set; }

    // UI language as a BCP-47 tag ("en", "zh-Hans"). Null = follow the Windows display language.
    public string? Language { get; set; }

    // Selected accent ramp id ("Amethyst" | "Green" | "Red" | "Charcoal"). Null = Amethyst, the app's identity colour.
    // Stored as the id rather than a hex value so the palette itself stays defined in Themes/Colors.xaml
    // and a future tweak to a ramp reaches everyone who picked it.
    public string? AccentColor { get; set; }

    // Glass effect (Acrylic backdrop behind a translucent title bar and nav rail). Nullable so "never set"
    // (→ default ON) is distinguishable from an explicit choice; the off switch is for slower PCs.
    public bool? EnableGlassmorphism { get; set; }

    // Left navigation sidebar collapsed to compact icon rail. Nullable so "never set" (→ default expanded)
    // is omitted when false.
    public bool? SidebarCollapsed { get; set; }

    // Games / Extensions hub header hidden down to a one-line strip. Nullable so "never set" (→ expanded)
    // is omitted when false.
    public bool? GamesHeaderCollapsed { get; set; }
    public bool? ExtensionsHeaderCollapsed { get; set; }

    // 1.11.0: snapshot the game's saves and live lua before a Fix is applied or a Depots preset is switched.
    public bool? SnapshotBeforeChanges { get; set; }

    // The user's own Hubcap (hubcapmanifest.com) API key. Null = not configured; key-gated sources stay
    // locked until set. NOTE: this is the ON-DISK form — a DPAPI-protected blob prefixed "dpapi:", not the
    // raw "smm_…" key. Always go through SettingsService.HubcapApiKey, which handles protect/unprotect and
    // the one-time migration of keys written before encryption existed; reading this field directly gets
    // you ciphertext.
    public string? HubcapApiKey { get; set; }

    // When true, register the app to launch on Windows sign-in (HKCU …\Run). Nullable so "never set"
    // (→ default OFF) is distinguishable from an explicit choice.
    public bool? StartWithWindows { get; set; }

    // When true, minimizing hides the window to the system tray instead of the taskbar. Nullable so
    // "never set" (→ default OFF) is distinguishable from an explicit choice.
    public bool? MinimizeToTray { get; set; }

    // "Close LuaTools and Steam" for the window's close button. Read and written only through CloseChoice, and
    // only counts while MinimizeToTray is off, so the two never contradict each other. Nullable: default OFF.
    public bool? CloseSteamWithWindow { get; set; }

    // When true, FastFetch auto-picks the first available source and downloads immediately.
    // Nullable so "never set" (→ default OFF) is distinguishable from an explicit choice.
    public bool? FastFetch { get; set; }

    // ── Cleartext source-availability lookup (see AppConfig.ManifestBackendUrl) ──────────────
    // When true (the DEFAULT), LuaTools may call GET {ManifestBackendUrl}/check_apis?appid=… to find out
    // which manifest sources have a given game.
    //
    // Default ON is a deliberate, and slightly uncomfortable, trade-off. The call is plain HTTP, so the
    // appid is visible on the network path. But it is also the DISCOVERY step for downloading: the source
    // list the user picks from IS its response. Turning it off by default would leave most users with no
    // sources at all except the key-gated Hubcap one — i.e. it would disable the app's main function to
    // hide an appid. So it stays on, is disclosed (InsecureMetadataNotice below), and can be switched off
    // by anyone who prefers the privacy to the feature.
    //
    // Set false to make LuaTools never contact that host. Downloading still works for sources that don't
    // need it (Hubcap with your own API key, drag-and-drop .lua/.zip, luatools:// links).
    public bool? EnableSourceAvailabilityChecks { get; set; }

    // How loudly to disclose that lookup: "once" (default, one notice per session), "always" (before
    // every call), or "off". Nullable so "never set" (→ "once") is distinguishable from an explicit
    // choice. Parsed by InsecureMetadataNoticeModeExtensions; an unrecognised value falls back to "once"
    // rather than silently disabling the disclosure.
    public string? InsecureMetadataNotice { get; set; }

    // LEGACY (v1.3.0 pre-release): superseded by InsecureMetadataNotice. Kept so an existing
    // "WarnOnInsecureMetadata": false keeps meaning "don't nag me" instead of silently reverting to
    // notices. Only consulted when InsecureMetadataNotice is unset.
    public bool? WarnOnInsecureMetadata { get; set; }

    // ── App self-update feed (advanced; no UI, edit settings.json by hand) ──────────────
    // GitHub repos publishing this fork's OWN Velopack releases, in priority order. EMPTY/UNSET = the app
    // never checks for updates of itself and makes no request. There is no compiled-in default on purpose:
    // upstream's feed publishes the official build, which would restore telemetry and DonateKeys.
    // Entries are validated by AppUpdateSources — https://github.com/<owner>/<repo> only, and the upstream
    // repos are refused outright. Unrelated to plugin/unlocker/manifest downloads, which have their own
    // sources and are unaffected either way.
    public string[]? AppUpdateRepos { get; set; }

    // ── Store-page plugin auto-update (advanced; no UI, edit settings.json by hand) ──
    // When true, an already-installed plugin is updated silently whenever Steam opens. That flow replaces
    // a DLL in the Steam ROOT (steam.exe loads it) and stops/restarts Steam to do it, all unattended.
    // AppUpdateRepos only governs the app updating ITSELF; before this key the only brake was a
    // `.luatools-dll-update-disabled` marker file in the Steam folder, which covers only the DLL half and
    // is documented in the code as a testing switch.
    //
    // DEFAULT OFF, which is a deliberate behaviour change from earlier builds. Placing an unreviewed
    // binary next to steam.exe and restarting Steam is the most powerful thing this app does, and it was
    // happening with no prompt and no way to decline. Opting in is a one-line edit; opting out after the
    // fact is not, because by then the DLL is already swapped. Update still happens the moment the user
    // presses Install/Update on the Plugin page, so nothing becomes unreachable — it stops being silent.
    //
    // Nullable so "never set" (→ default OFF) is distinguishable from an explicit choice.
    public bool? PluginAutoUpdate { get; set; }

    // ── Store-page plugin source (Plugin page) — the user's chosen creator/repo ──
    // "owner/repo", selected on the Plugin page. Only a slug that names one of AppConfig.PluginSources is
    // honoured; anything else is ignored in favour of the default (see PluginSourceSelection). This file
    // therefore SELECTS a compiled-in source and can never introduce one — which matters because the
    // install it governs places a DLL next to steam.exe.
    // Nullable so "never chosen" is distinguishable from a choice, which is what lets an existing install
    // keep the source it actually came from instead of being moved by an app update.
    public string? PluginSource { get; set; }

    // ── GitHub mirror overrides (advanced; no UI, edit settings.json by hand) ──
    // The defaults are public third-party proxies used only when github.com is unreachable. Set either
    // list to [] to disable mirrors entirely (direct connections only), or to your own https prefixes.
    // Null = keep the compiled-in default. Each entry is a PREFIX and must end with "/".
    // See GithubMirrors for the full explanation.
    public string[]? GithubDownloadMirrors { get; set; }
    public string[]? GithubApiMirrors { get; set; }
}

public sealed class SettingsService
{
    /// <summary>The app's real storage location: %AppData%\LuaToolsAmethyst.</summary>
    internal static string DefaultDirectory => AppDataMigrator.CurrentDirectory;

    // Instance (not static) so tests can point an instance at a temp folder. These were static readonly,
    // which meant any test of the load/save/migrate logic would read and overwrite the developer's real
    // settings.json — so that logic simply went untested.
    private readonly string _dir;
    private readonly string _filePath;
    private readonly string _tmpPath;
    private readonly string _bakPath;

    /// <summary>Cached: JsonSerializerOptions is expensive to construct and was being allocated on every
    /// single Save().</summary>
    private static readonly JsonSerializerOptions JsonWriteOptions = new() { WriteIndented = true };

    private AppSettings _settings = new();

    /// <summary>Encrypts a blob with DPAPI. Indirected only so a test can simulate the profile where it
    /// isn't available — the fallback that path takes is security-relevant and was previously silent.</summary>
    private readonly Func<byte[], byte[]> _encrypt;

    /// <summary>Where the DPAPI-unavailable warning goes. Defaults to <see cref="AppLog"/>, which is
    /// the app's only service-reachable file sink and already routes everything through
    /// <see cref="LogSanitizer"/> — its name is narrower than its actual role.</summary>
    private readonly Action<string> _log;

    private readonly bool _publishGlobal;

    public SettingsService() : this(DefaultDirectory, publishGlobal: true) { }

    /// <summary>Test seam: an isolated directory, and optionally a failing encryptor plus a capturing log
    /// sink so the DPAPI fallback can be exercised on a machine where DPAPI works perfectly well.</summary>
    internal SettingsService(
        string directory, Func<byte[], byte[]>? encrypt = null, Action<string>? log = null,
        bool publishGlobal = false)
    {
        // Assigned before Load()/MigrateHubcapKey(), both of which can reach TryProtect().
        _encrypt = encrypt ?? (data => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        _log = log ?? AppLog.Log;
        _publishGlobal = publishGlobal;

        _dir = directory;
        _filePath = Path.Combine(directory, "settings.json");
        _tmpPath = _filePath + ".tmp";
        _bakPath = _filePath + ".bak";

        Load();
        MigrateHubcapKey();

        // Publish any mirror override to the static holder GithubProxy.Candidates reads. Done here because
        // this service is constructed first in the DI graph, and because Velopack's downloader reaches
        // Candidates from a context with no DI scope. No-op when neither key is present.
        GithubMirrors.Configure(_settings.GithubDownloadMirrors, _settings.GithubApiMirrors);

        if (_publishGlobal)
            DnsFallbackSession.Shared.Mode = DnsMode;
    }

    /// <summary>User-chosen Steam folder. Null = auto-detect from registry. Persisted only when set.</summary>
    public string? SteamPathOverride
    {
        get => _settings.SteamPathOverride;
        set
        {
            _settings.SteamPathOverride = string.IsNullOrWhiteSpace(value) ? null : value;
            Save();
        }
    }

    /// <summary>Selected unlocker backend ("SteamTools" | "OpenSteamTools"), or null if never chosen.</summary>
    public string? SelectedMode
    {
        get => _settings.SelectedMode;
        set { _settings.SelectedMode = string.IsNullOrWhiteSpace(value) ? null : value; Save(); }
    }

    /// <summary>When true (default), installs don't lock manifests so apps keep auto-updating.</summary>
    public bool AutoUpdateApps
    {
        get => _settings.AutoUpdateApps ?? true; // default ON
        set { _settings.AutoUpdateApps = value; Save(); }
    }

    /// <summary>Manage-page results-per-page (default 24). 0 = "All" (single infinite scroll).</summary>
    public int ManagePageSize
    {
        get => _settings.ManagePageSize ?? 24; // default 24
        set { _settings.ManagePageSize = value; Save(); }
    }

    /// <summary>The built-in save-backup folder, used when <see cref="SaveBackupFolder"/> is unset or unusable.</summary>
    internal static string DefaultSaveBackupFolder { get; } = Path.Combine(DefaultDirectory, "SaveBackups");

    /// <summary>User-chosen save-backup folder. Null = <see cref="DefaultSaveBackupFolder"/>. Only a
    /// fully-qualified path is kept: settings.json is writable by any process running as the user, and a
    /// relative value would resolve against whatever the working directory happens to be.</summary>
    public string? SaveBackupFolder
    {
        get => _settings.SaveBackupFolder;
        set
        {
            _settings.SaveBackupFolder = !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? value : null;
            Save();
        }
    }

    /// <summary>The folder backups actually go to: the custom one when set and still fully qualified, else the default.</summary>
    public string EffectiveSaveBackupFolder =>
        _settings.SaveBackupFolder is { } f && Path.IsPathFullyQualified(f) ? f : DefaultSaveBackupFolder;

    /// <summary>Manifest backup mode (default <see cref="Backups.ManifestBackupMode.Disabled"/>).</summary>
    public Backups.ManifestBackupMode ManifestBackupMode
    {
        get => Enum.TryParse(_settings.ManifestBackupMode, ignoreCase: true, out Backups.ManifestBackupMode m)
               && Enum.IsDefined(m) ? m : Backups.ManifestBackupMode.Disabled;
        set
        {
            _settings.ManifestBackupMode = value == Backups.ManifestBackupMode.Disabled ? null : value.ToString();
            Save();
        }
    }

    /// <summary>Folder manifest backups go to, or null. Only a fully-qualified path is kept (same rule as
    /// <see cref="SaveBackupFolder"/>); the full destination policy is applied at the point of use.</summary>
    public string? ManifestBackupFolder
    {
        get => _settings.ManifestBackupFolder is { } f && Path.IsPathFullyQualified(f) ? f : null;
        set
        {
            _settings.ManifestBackupFolder = !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? value : null;
            Save();
        }
    }
    /// <summary>Read-only custom package source folder, or null. Only a fully-qualified path is kept; the full policy
    /// (exists, not a link, not overlapping the vault) is applied at the point of use.</summary>
    public string? CustomSourceDirectory
    {
        get => _settings.CustomSourceDirectory is { } f && Path.IsPathFullyQualified(f) ? f : null;
        set
        {
            _settings.CustomSourceDirectory = !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? value : null;
            Save();
        }
    }

    /// <summary>The folders registered for <paramref name="appId"/>. Re-validated by every consumer: settings.json
    /// is writable by any process of the user.</summary>
    public IReadOnlyList<string> GetCustomSaveFolders(long appId)
    {
        lock (_saveLock)
            return _settings.CustomSaveFolders is { } all && all.TryGetValue(appId, out var list) ? [.. list] : [];
    }

    /// <summary>Every registered (appid, folder) pair, for the Settings page.</summary>
    public IReadOnlyList<(long AppId, string Path)> AllCustomSaveFolders()
    {
        lock (_saveLock)
            return [.. (_settings.CustomSaveFolders ?? []).OrderBy(static kv => kv.Key)
                .SelectMany(static kv => kv.Value.Select(path => (kv.Key, path)))];
    }

    /// <summary>Register <paramref name="path"/> as a save folder of <paramref name="appId"/>. False when it is not an
    /// acceptable folder (relative, drive root, Windows, Program Files); true also when it was already there.</summary>
    public bool AddCustomSaveFolder(long appId, string path)
    {
        if (appId <= 0 || !Backups.SaveLocationCatalog.IsAcceptableCustomFolder(path)) return false;
        string full = Path.GetFullPath(path).TrimEnd('\\');
        lock (_saveLock)
        {
            var all = _settings.CustomSaveFolders ??= [];
            if (!all.TryGetValue(appId, out var list)) all[appId] = list = [];
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
            Save();
        }
        return true;
    }

    public void RemoveCustomSaveFolder(long appId, string path)
    {
        lock (_saveLock)
        {
            if (_settings.CustomSaveFolders is not { } all || !all.TryGetValue(appId, out var list)) return;
            list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (list.Count == 0) all.Remove(appId);
            if (all.Count == 0) _settings.CustomSaveFolders = null;
            Save();
        }
    }

    /// <summary>Fixes-page results-per-page (default 24). 0 = "All" (single infinite scroll).</summary>
    public int FixesPageSize
    {
        get => _settings.FixesPageSize ?? 24; // default 24
        set { _settings.FixesPageSize = value; Save(); }
    }

    /// <summary>Builds-page game-list results-per-page (default 10). 0 = "All". Smaller than the other
    /// pages' 24 — this list is a narrow sidebar next to the build detail, not a full-width grid.</summary>
    public int BuildsPageSize
    {
        get => _settings.BuildsPageSize ?? 10; // default 10
        set { _settings.BuildsPageSize = value; Save(); }
    }

    /// <summary>Manage-page layout mode (default <see cref="LibraryViewMode.Grid"/>).</summary>
    public LibraryViewMode ManageViewMode
    {
        get => LibraryViewModeParser.Parse(_settings.ManageViewMode);
        set { _settings.ManageViewMode = value == LibraryViewMode.Grid ? null : nameof(LibraryViewMode.List); Save(); }
    }

    /// <summary>Depots-page layout mode (default <see cref="LibraryViewMode.Grid"/>).</summary>
    public LibraryViewMode DepotsViewMode
    {
        get => LibraryViewModeParser.Parse(_settings.DepotsViewMode);
        set { _settings.DepotsViewMode = value == LibraryViewMode.Grid ? null : nameof(LibraryViewMode.List); Save(); }
    }

    /// <summary>Fixes-page layout mode (default <see cref="LibraryViewMode.Grid"/>).</summary>
    public LibraryViewMode FixesViewMode
    {
        get => LibraryViewModeParser.Parse(_settings.FixesViewMode);
        set { _settings.FixesViewMode = value == LibraryViewMode.Grid ? null : nameof(LibraryViewMode.List); Save(); }
    }

    /// <summary>UI language tag ("en" | "zh-Hans"), or null to follow the Windows display language.</summary>
    public string? Language
    {
        get => _settings.Language;
        set { _settings.Language = string.IsNullOrWhiteSpace(value) ? null : value; Save(); }
    }

    /// <summary>Selected accent ramp id, or null to use the default. Unknown values are tolerated on read
    /// (see <c>AccentPalette.FromId</c>) so a settings file written by a newer build still themes.</summary>
    public string? AccentColor
    {
        get => _settings.AccentColor;
        set { _settings.AccentColor = string.IsNullOrWhiteSpace(value) ? null : value; Save(); }
    }

    /// <summary>
    /// The user's Hubcap API key ("smm_…"), or null if not configured.
    /// <para>
    /// Stored DPAPI-protected (CurrentUser), not as plain text. It is a live credential that authenticates
    /// paid downloads against hubcapmanifest.com, and settings.json is a world-readable file in the user's
    /// roaming profile — so it was previously readable by anything that could open that file, including
    /// anything that syncs the roaming profile off the machine. This now matches how auth.dat has always
    /// treated the Supabase session. See <see cref="MigrateHubcapKey"/> for existing plaintext keys.
    /// </para>
    /// </summary>
    public string? HubcapApiKey
    {
        get => _sessionHubcapKey ?? Unprotect(_settings.HubcapApiKey);
        set
        {
            string? plain = string.IsNullOrWhiteSpace(value) ? null : value;
            _sessionHubcapKey = null;
            _settings.HubcapApiKey = plain is null ? null : TryProtect(plain);
            // Fail-closed: when DPAPI refused, the key lives only in this process and disk keeps nothing.
            if (plain is not null && _settings.HubcapApiKey is null) _sessionHubcapKey = plain;
            Save();
        }
    }

    /// <summary>True when DPAPI failed and the Hubcap key is held in memory only: it works this session
    /// and is gone after a restart. The UI surfaces this so the user is not surprised.</summary>
    public bool HubcapKeyIsSessionOnly => _sessionHubcapKey is not null;

    private string? _sessionHubcapKey;

    /// <summary>Marks a value as DPAPI-protected. Its absence is what identifies a pre-migration
    /// plaintext key, so it must never change.</summary>
    private const string ProtectedPrefix = "dpapi:";

    /// <summary>The "dpapi:" blob, or null when DPAPI is unavailable. NEVER returns the plain text: a
    /// credential is not written to a world-readable settings.json as a fallback.</summary>
    private string? TryProtect(string plain)
    {
        try
        {
            byte[] enc = _encrypt(Encoding.UTF8.GetBytes(plain));
            return ProtectedPrefix + Convert.ToBase64String(enc);
        }
        catch (Exception ex)
        {
            // The message names the failure type only, never the value; the sink sanitizes on top.
            SafeLog($"SettingsService: DPAPI unavailable ({ex.GetType().Name}). "
                  + "The Hubcap API key is kept in memory for this session only and is NOT written to settings.json.");
            return null;
        }
    }

    /// <summary>Log without ever letting the logger become the thing that fails a settings write.</summary>
    private void SafeLog(string message)
    {
        try { _log(LogSanitizer.Sanitize(message)); } catch { /* diagnostics are never worth a crash */ }
    }

    private static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        if (!stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            return stored; // written before the migration (see MigrateHubcapKey)

        try
        {
            byte[] plain = ProtectedData.Unprotect(
                Convert.FromBase64String(stored[ProtectedPrefix.Length..]), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            // Copied from another user/machine, or corrupt — undecryptable here. Report "not configured"
            // so Settings prompts for the key again rather than sending garbage to Hubcap.
            return null;
        }
    }

    /// <summary>One-time upgrade of an existing plaintext key to the protected form, on first load after
    /// this change. Runs before anything can read the property, and is a no-op afterwards.</summary>
    private void MigrateHubcapKey()
    {
        string? stored = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(stored) || stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            return;
        // DPAPI down: scrub the legacy plaintext from disk and keep it for this session only (fail-closed).
        string? protectedKey = TryProtect(stored);
        _settings.HubcapApiKey = protectedKey;
        if (protectedKey is null) _sessionHubcapKey = stored;
        Save();
        // Save() copied the PREVIOUS settings.json — the plaintext key — to settings.json.bak. Replace that copy
        // with the file just written (or drop it), so the key is not left on disk in the clear beside it.
        try
        {
            if (File.Exists(_filePath)) File.Copy(_filePath, _bakPath, overwrite: true);
            else if (File.Exists(_bakPath)) File.Delete(_bakPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SafeLog("Hubcap key migration: could not replace settings.json.bak, which may still hold the old key: " + ex.Message);
        }
    }

    /// <summary>
    /// Glass effect on the main window (default ON): Windows 11 Acrylic behind a translucent title bar and nav
    /// rail. Pages stay on their solid background. Where it is unavailable (Windows 10, high contrast) the
    /// window is solid whatever this says; see <see cref="Themes.GlassPolicy"/>.
    /// </summary>
    public bool EnableGlassmorphism
    {
        get => _settings.EnableGlassmorphism ?? true; // default ON
        set { _settings.EnableGlassmorphism = value; Save(); }
    }

    /// <summary>When true, the left navigation sidebar starts collapsed to a compact icon rail (default OFF).</summary>
    public bool SidebarCollapsed
    {
        get => _settings.SidebarCollapsed ?? false; // default OFF (expanded)
        set { _settings.SidebarCollapsed = value ? true : null; Save(); }
    }

    /// <summary>When true, the Games hub opens with its title, subtitle and tabs hidden (default OFF).</summary>
    public bool GamesHeaderCollapsed
    {
        get => _settings.GamesHeaderCollapsed ?? false;
        set { _settings.GamesHeaderCollapsed = value ? true : null; Save(); }
    }

    /// <summary>When true, the Extensions hub opens with its title, subtitle and tabs hidden (default OFF).</summary>
    public bool ExtensionsHeaderCollapsed
    {
        get => _settings.ExtensionsHeaderCollapsed ?? false;
        set { _settings.ExtensionsHeaderCollapsed = value ? true : null; Save(); }
    }

    /// <summary>When true, applying a Fix or switching a Depots preset first snapshots the game's saves and its live
    /// lua (default OFF, so nothing changes for anyone who has not asked for it).</summary>
    public bool SnapshotBeforeChanges
    {
        get => _settings.SnapshotBeforeChanges ?? false;
        set { _settings.SnapshotBeforeChanges = value ? true : null; Save(); }
    }

    /// <summary>When true, the app is registered to launch on Windows sign-in (default OFF).</summary>
    public bool StartWithWindows
    {
        get => _settings.StartWithWindows ?? false; // default OFF
        set { _settings.StartWithWindows = value; Save(); }
    }

    /// <summary>
    /// When true, closing the window hides it to the system tray instead of quitting (default ON).
    ///
    /// <para>
    /// The default was OFF, which made the X button kill the app outright — and with it the local HTTP
    /// bridge the Steam plugin talks to, so the store-page integration went dead the moment the user tidied
    /// the window away. Closing to the tray is what a background helper is expected to do; quitting is
    /// still one click away, in the tray's "Exit". Anyone who wants the old behaviour turns the setting off
    /// and that choice is persisted, so this default only decides for users who never expressed one.
    /// </para>
    /// </summary>
    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray ?? true; // default ON — see the note above
        set { _settings.MinimizeToTray = value; Save(); }
    }

    /// <summary>
    /// True only when the user has DELIBERATELY asked for a tray-resident app — not when
    /// <see cref="MinimizeToTray"/> merely reads true from its default.
    ///
    /// <para>
    /// The distinction exists for one caller: a cold, headless <c>luatools://install/silent/&lt;id&gt;</c>
    /// launch, which any web page can trigger. That launch exits once the install is reported, so it does
    /// not leave a process and a tray icon behind that the user never asked to start. Keying that on the
    /// effective <see cref="MinimizeToTray"/> would, now that it defaults ON, mean every such launch stayed
    /// resident. Keying it on an explicit choice preserves both behaviours: opt in and the app stays, say
    /// nothing and the silent install cleans up after itself.
    /// </para>
    /// </summary>
    public bool WantsResidentTrayApp => _settings.MinimizeToTray is true;

    /// <summary>What the window's close button does. Stored as <see cref="MinimizeToTray"/> plus one more flag,
    /// so a settings.json from before this choice existed reads exactly as it did.</summary>
    public CloseChoice CloseChoice
    {
        get => MinimizeToTray ? CloseChoice.Tray
            : _settings.CloseSteamWithWindow is true ? CloseChoice.AppAndSteam : CloseChoice.App;
        set
        {
            _settings.MinimizeToTray = value == CloseChoice.Tray;
            _settings.CloseSteamWithWindow = value == CloseChoice.AppAndSteam ? true : null;
            Save();
        }
    }

    /// <summary>When true, FastFetch auto-picks the first available source and downloads immediately (default OFF).</summary>
    public bool FastFetch
    {
        get => _settings.FastFetch ?? false; // default OFF
        set { _settings.FastFetch = value; Save(); }
    }

    /// <summary>
    /// Whether LuaTools may perform the cleartext source-availability lookup (default ON). Turning it off
    /// stops the app contacting that host at all, at the cost of the source list it produces — see the
    /// field comment on <see cref="AppSettings.EnableSourceAvailabilityChecks"/>.
    /// </summary>
    public bool EnableSourceAvailabilityChecks
    {
        get => _settings.EnableSourceAvailabilityChecks ?? true; // default ON — it is the download discovery step
        set { _settings.EnableSourceAvailabilityChecks = value; Save(); }
    }

    /// <summary>How often to disclose that lookup. Default <see cref="InsecureMetadataNoticeMode.Once"/>.</summary>
    public InsecureMetadataNoticeMode InsecureMetadataNotice =>
        InsecureMetadataNoticeModeExtensions.ParseNoticeMode(
            _settings.InsecureMetadataNotice, _settings.WarnOnInsecureMetadata);

    /// <summary>
    /// Repos publishing this fork's own Velopack releases. Empty = self-update disabled (the default);
    /// entries are validated and upstream repos refused by <see cref="AppUpdateSources"/>.
    /// </summary>
    public string[]? AppUpdateRepos => _settings.AppUpdateRepos;

    /// <summary>
    /// Whether the store-page plugin may update itself unattended on Steam open (default OFF). See the
    /// field comment on <see cref="AppSettings.PluginAutoUpdate"/> for why this is separate from
    /// <see cref="AppUpdateRepos"/> and why the default is off.
    /// </summary>
    public bool PluginAutoUpdate
    {
        get => _settings.PluginAutoUpdate ?? false; // default OFF — silent DLL swaps require opt-in
        set { _settings.PluginAutoUpdate = value; Save(); }
    }

    /// <summary>
    /// The plugin source the user picked on the Plugin page ("owner/repo"), or null if never chosen.
    ///
    /// <para>
    /// Stored raw and validated at the point of USE, not here: <see cref="PluginSourceSelection"/> matches
    /// it against the compiled-in catalogue and falls back to the default when it names nothing, so a
    /// hand-edited or stale settings.json cannot point an install at an arbitrary repository. Validating
    /// on write instead would leave the file's existing contents unchecked, which is the case that
    /// actually matters.
    /// </para>
    /// </summary>
    public string? PluginSource
    {
        get => _settings.PluginSource;
        set { _settings.PluginSource = string.IsNullOrWhiteSpace(value) ? null : value; Save(); }
    }

    /// <summary>Cloudflare DoH fallback mode for allowlisted hosts (default <see cref="Services.DnsMode.Auto"/>).</summary>
    public DnsMode DnsMode
    {
        get => _settings.DnsMode ?? DnsMode.Auto;
        set
        {
            _settings.DnsMode = value;
            if (_publishGlobal)
            {
                DnsFallbackSession.Shared.Mode = value;
                // Back to Auto = a clean slate: a DNS failure seen under another mode must not keep forcing DoH.
                if (value == DnsMode.Auto) DnsFallbackSession.Shared.Reset();
            }
            Save();
        }
    }

    /// <summary>True once the user closed the Fixes tab's "installed games with no fix" InfoBar. Default false.</summary>
    public bool FixesOrphanBannerDismissed
    {
        get => _settings.FixesOrphanBannerDismissed ?? false;
        set { _settings.FixesOrphanBannerDismissed = value ? true : null; Save(); }
    }

    /// <summary>
    /// Whether the startup background health scan opens its completion pop-up even when everything is
    /// healthy (default OFF — pops up automatically only on Steam updates or detected failures).
    /// </summary>
    public bool HealthScanShowPopupWhenHealthy
    {
        get => _settings.HealthScanShowPopupWhenHealthy ?? false;
        set { _settings.HealthScanShowPopupWhenHealthy = value ? true : null; Save(); }
    }

    private void Load()
    {
        // Prefer the primary file; fall back to the last-good .bak. Crucially, NEVER silently reset a
        // corrupt-but-present file to defaults (a later Save would then overwrite it and lose real data) —
        // move it aside to .corrupt so it's preserved and can't be clobbered.
        if (TryLoad(_filePath)) return;
        PreserveCorrupt(_filePath);
        if (TryLoad(_bakPath)) return;
        _settings = new AppSettings();
    }

    private bool TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            if (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) is { } loaded)
            {
                _settings = loaded;
                return true;
            }
        }
        catch { /* missing / truncated / invalid JSON → caller falls through */ }
        return false;
    }

    /// <summary>A present-but-unparseable settings file is moved aside (not deleted) so its contents survive
    /// for manual recovery and a subsequent Save can't overwrite it.</summary>
    private static void PreserveCorrupt(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0)
                File.Move(path, path + ".corrupt", overwrite: true);
        }
        catch { /* best effort */ }
    }

    /// <summary>Serializes writers. This is a DI SINGLETON written from several threads — the UI thread
    /// (settings toggles), and background work such as <see cref="UnlockerService"/>'s install/detect path
    /// setting SelectedMode. Two overlapping Save() calls previously raced on the same temp file and the
    /// File.Move, throwing IOException out of a plain property setter with no global handler to catch it.
    /// <para>Per-instance (not static): the lock guards <em>this</em> instance's file, and a static lock
    /// would serialise unrelated instances against each other — which in the test suite means two isolated
    /// temp directories contending for one lock.</para></summary>
    private readonly object _saveLock = new();

    private void Save()
    {
        lock (_saveLock) { SaveCore(); }
    }

    private void SaveCore()
    {
        // Nothing worth persisting → don't leave a settings file behind.
        // Every persisted field must be listed here. A field left out is treated as "nothing worth
        // keeping", so a user whose ONLY change was that setting gets the file deleted and the setting
        // silently lost on the next save. (FixesPageSize was missing.)
        bool empty = _settings.SteamPathOverride is null
            && _settings.SelectedMode is null
            && _settings.AutoUpdateApps is null
            && _settings.ManagePageSize is null
            && _settings.SaveBackupFolder is null
            && _settings.ManifestBackupMode is null
            && _settings.ManifestBackupFolder is null
            && _settings.CustomSourceDirectory is null
            && _settings.CustomSaveFolders is null
            && _settings.FixesPageSize is null
            && _settings.BuildsPageSize is null
            && _settings.ManageViewMode is null
            && _settings.DepotsViewMode is null
            && _settings.FixesViewMode is null
            && _settings.Language is null
            && _settings.AccentColor is null
            && _settings.EnableGlassmorphism is null
            && _settings.SidebarCollapsed is null
            && _settings.GamesHeaderCollapsed is null
            && _settings.ExtensionsHeaderCollapsed is null
            && _settings.SnapshotBeforeChanges is null
            && _settings.HubcapApiKey is null
            && _settings.StartWithWindows is null
            && _settings.MinimizeToTray is null
            && _settings.CloseSteamWithWindow is null
            && _settings.FastFetch is null
            && _settings.EnableSourceAvailabilityChecks is null
            && _settings.InsecureMetadataNotice is null
            && _settings.WarnOnInsecureMetadata is null
            && _settings.AppUpdateRepos is null
            && _settings.PluginAutoUpdate is null
            && _settings.PluginSource is null
            && _settings.GithubDownloadMirrors is null
            && _settings.GithubApiMirrors is null
            && _settings.DnsMode is null
            && _settings.FixesOrphanBannerDismissed is null
            && _settings.HealthScanShowPopupWhenHealthy is null;
        if (empty)
        {
            foreach (string p in new[] { _filePath, _bakPath, _tmpPath })
                try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { /* best effort */ }
            return;
        }

        Directory.CreateDirectory(_dir);
        string json = JsonSerializer.Serialize(_settings, JsonWriteOptions);

        // Atomic write: fill a temp file, then rename it over the target. A crash/kill mid-write can only
        // ever truncate the .tmp — the live settings.json is replaced by an atomic move (same-volume rename)
        // and is therefore never left half-written. (This class of loss is exactly what a forced kill during
        // a plain WriteAllText caused.) A .bak of the last good file is kept as a second recovery source.
        //
        // Guarded: a transient lock (AV scanner, indexer, backup tool) on settings.json must not throw out
        // of what looks to callers like a plain property assignment. The value is already live in memory;
        // losing the persist is a much smaller problem than taking down the app.
        try
        {
            File.WriteAllText(_tmpPath, json);
            try { if (File.Exists(_filePath)) File.Copy(_filePath, _bakPath, overwrite: true); }
            catch (IOException) { /* best effort — the .bak is a secondary recovery source */ }
            File.Move(_tmpPath, _filePath, overwrite: true);
        }
        catch (IOException) { /* locked — keep the in-memory value, retry on the next Save */ }
        catch (UnauthorizedAccessException) { /* denied — same */ }
    }
}
