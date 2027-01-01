using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using Velopack;

namespace LuaToolsGui;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // MUST run before any WPF/UI work — handles Velopack install/update hooks,
        // then no-ops on a normal launch.
        //
        // OnBeforeUninstall is what stops an uninstall from leaving live traces behind. Velopack removes
        // only the app's own folder, while this app deliberately writes into the Steam root and HKCU —
        // most importantly the CDP marker, which keeps Steam opening an unauthenticated debug port on
        // 127.0.0.1:8080 for as long as it exists. See UninstallCleanup for the full list and rationale.
        // The callback is "fast": it must not prompt, must not block, and must not throw — UninstallCleanup
        // guards every step internally and reports failures rather than propagating them.
        //
        // SetAutoApplyOnStartup(false): Velopack's default is to apply any already-downloaded newer package
        // at launch. Self-update is opt-in here (AppConfig.GithubReleasesRepos is empty), so a package left
        // on disk — e.g. staged while the user had opted in, then they turned it off — must not swap the
        // binary under them at the next start. An opted-in update still applies on exit (UpdateService).
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => RunUninstallCleanup())
            .Run();

        // Check if we were launched with a luatools:// protocol URL.
        string? protocolUrl = null;
        bool startMinimized = false;
        bool trayLocked = false;
        if (args is { Length: > 0 })
        {
            foreach (var arg in args)
            {
                if (arg.StartsWith("luatools://", StringComparison.OrdinalIgnoreCase))
                {
                    protocolUrl = arg;
                }
                else if (arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                {
                    startMinimized = true;
                }
                else if (arg.Equals("--tray-locked", StringComparison.OrdinalIgnoreCase))
                {
                    trayLocked = true;
                }
            }
        }

        // Only one instance may run: two copies share %AppData%\LuaToolsAmethyst (auth.dat,
        // caches) and would lock each other's files (e.g. a token write failing on login).
        using var single = new Mutex(initiallyOwned: true, "LuaToolsGui.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            // Launched from a browser protocol link → write the URL to a temp file so the live
            // instance can pick it up, then signal it to surface and handle the URL.
            if (protocolUrl is not null)
            {
                // Same data folder the live instance resolved: without this a fallback to the legacy folder
                // would have the link written where nobody reads it, and create the new folder on the way.
                Services.AppDataMigrator.ApplyFallback();
                Services.ProtocolService.WritePending(protocolUrl);
            }

            // Already running (possibly hidden in the tray) — poke the live instance to surface its
            // window, then bow out. This is what users expect when they relaunch the app.
            // Exception: a --minimized relaunch explicitly wants to stay silent (this is what our
            // Steam DLL hijack passes on every launch — steam.exe loads it into more than one
            // process/thread per boot, so DllMain and this whole Main() can legitimately run more
            // than once in the same Steam startup). Don't surface the window for that duplicate.
            if (!startMinimized)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ShowWindowEventName, out var signal))
                    {
                        signal.Set();
                        signal.Dispose();
                    }
                }
                catch { /* best effort — if signalling fails, just exit quietly */ }
            }

            // A --tray-locked relaunch (the loader passes this) asks the live instance to switch close-to-tray
            // on for the session — otherwise, if the app was already open WITHOUT the flag when the loader
            // ran, it would stay killable by a window close (this second process exits without the live one
            // ever learning about the flag).
            if (trayLocked)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(EnableTrayLockEventName, out var tl))
                    {
                        tl.Set();
                        tl.Dispose();
                    }
                }
                catch { /* best effort */ }

                // A --tray-locked relaunch is the loader firing on Steam-open. Poke the live instance to
                // re-run its update flow (app + plugin), so an already-running app still updates when the
                // user opens Steam. Gated to --tray-locked so manual/protocol relaunches never trigger it.
                try
                {
                    if (EventWaitHandle.TryOpenExisting(RecheckUpdatesEventName, out var ru))
                    {
                        ru.Set();
                        ru.Dispose();
                    }
                }
                catch { /* best effort */ }
            }
            return;
        }

        // First instance. Only now, with the mutex held, may the data folder be migrated: a second process
        // must exit above without touching it, and two migrations must never run at once.
        // One-time first-boot migration from %AppData%\LuaToolsGui to %AppData%\LuaToolsAmethyst. Must run
        // BEFORE ApplyUiCulture() (which reads settings.json and may write to AppLog).
        Services.AppDataMigrator.MigrateIfNeeded();

        // Set the UI culture before any WPF element is created, so x:Static resource lookups (which
        // resolve once at parse time) pick up the right language from the first frame.
        ApplyUiCulture();

        // Register the luatools:// protocol handler so browser links can open the app.
        Services.ProtocolService.Register();

        // Store the URL so App.OnStartup can route it.
        StartupUrl = protocolUrl;
        StartMinimized = startMinimized;
        SessionTrayLock = trayLocked;
        LaunchedTrayLocked = trayLocked;

        // The live instance listens on this named event; a second launch sets it (above) to ask us to
        // restore/focus the main window. Created before App.Run so it exists before any relaunch races us.
        ShowWindowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        EnableTrayLockSignal = new EventWaitHandle(false, EventResetMode.AutoReset, EnableTrayLockEventName);
        RecheckUpdatesSignal = new EventWaitHandle(false, EventResetMode.AutoReset, RecheckUpdatesEventName);

        var app = new App();
        app.InitializeComponent();
        app.Run();

        ShowWindowSignal.Dispose();
        EnableTrayLockSignal.Dispose();
        RecheckUpdatesSignal.Dispose();
    }

    /// <summary>
    /// Uninstall-time cleanup of everything LuaTools wrote outside its own install folder. Wrapped in a
    /// catch-all on top of UninstallCleanup's own guards: a failure here must never leave the user with a
    /// half-uninstalled app, so the uninstall always proceeds.
    /// </summary>
    private static void RunUninstallCleanup()
    {
        try
        {
            string appData = Services.AppDataMigrator.CurrentDirectory;

            var report = Services.UninstallCleanup.Run(
                Services.UninstallCleanup.DetectSteamDir(), appData);

            // Best-effort breadcrumb next to the app, since %AppData% has just been removed. Written last
            // so a failure to log cannot prevent the cleanup itself.
            if (report.Failures.Count > 0)
            {
                string log = Path.Combine(Path.GetTempPath(), "luatools-uninstall.log");
                File.AppendAllText(log,
                    $"[{Services.AppLog.Stamp(DateTime.Now)}] cleanup finished with " +
                    $"{report.Failures.Count} problem(s): {string.Join("; ", report.Failures)}" +
                    Environment.NewLine);
            }
        }
        catch { /* never block an uninstall */ }
    }

    /// <summary>Named event a second instance sets to ask the running one to surface its window.</summary>
    private const string ShowWindowEventName = "LuaToolsGui.ShowWindow";

    /// <summary>Owned by the live instance; App wires a listener that restores the window when it's set.</summary>
    internal static EventWaitHandle? ShowWindowSignal;

    /// <summary>Named event a second (--tray-locked) instance sets to ask the running one to enable
    /// close-to-tray for the session, so the loader's protection applies even to an already-open app.</summary>
    private const string EnableTrayLockEventName = "LuaToolsGui.EnableTrayLock";

    /// <summary>Owned by the live instance; App wires a listener that sets SessionTrayLock when it's set.</summary>
    internal static EventWaitHandle? EnableTrayLockSignal;

    /// <summary>Named event a --tray-locked second instance (the loader relaunching on Steam-open) sets to
    /// ask the running app to re-run its update flow — otherwise an already-running app would never update
    /// just from the user opening Steam.</summary>
    private const string RecheckUpdatesEventName = "LuaToolsGui.RecheckUpdates";

    /// <summary>Owned by the live instance; App wires a listener that runs the update flow when it's set.</summary>
    internal static EventWaitHandle? RecheckUpdatesSignal;

    /// <summary>Protocol URL passed via command line on first launch; consumed by App.OnStartup.</summary>
    internal static string? StartupUrl;

    /// <summary>True when the app was launched with --minimized (from the loader DLL).</summary>
    internal static bool StartMinimized;

    /// <summary>True when launched with --tray-locked (the loader DLL passes this): the window's close
    /// button minimizes to the tray for THIS session regardless of the saved MinimizeToTray setting, so the
    /// backend can't be killed by an accidental window close — only the tray "Exit" item fully quits. This
    /// is in-memory only and never written to settings, so a normal launch keeps the user's real setting.</summary>
    internal static bool SessionTrayLock;

    /// <summary>True only when THIS process was started with --tray-locked (the loader, on Steam-open).
    /// Unlike <see cref="SessionTrayLock"/>, a later signal never sets it: it gates the tray "Exit" closing
    /// Steam, which must not happen to a Steam session the user opened around a manually-launched app.</summary>
    internal static bool LaunchedTrayLocked;

    // Supported UI languages (a Strings.<tag>.resx exists for each). A saved/OS culture not in here
    // falls back to English. Keep in sync with the Settings language dropdown.
    private static readonly string[] SupportedLanguages =
    [
        "en", "zh-Hans", "zh-Hant", "ja", "ko",
        "es", "es-419", "pt-BR", "pt-PT", "fr", "de", "it", "nl", "pl",
        "ru", "uk", "tr", "ar",
        "cs", "hu", "ro", "el", "bg", "th", "vi", "id", "da", "fi", "nb", "sv",
    ];

    /// <summary>Resolve the UI language (saved setting → OS display language → English) and apply it to
    /// the thread + WPF before any UI is built.</summary>
    private static void ApplyUiCulture()
    {
        try
        {
            string tag = ResolveLanguageTag();
            var culture = new CultureInfo(tag);

            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;

            // Make WPF date/number formatting (and any xml:lang-aware rendering) follow the UI culture.
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
        }
        catch (Exception ex)
        {
            LuaToolsGui.Services.AppLog.Log($"Program: could not apply the UI culture to WPF (falling back to default): {ex.GetType().Name}: {ex.Message}");
            // Never let a culture problem stop the app from launching — fall through to default (English).
        }
    }

    /// <summary>Saved language from settings.json if set + supported; else the OS display language if
    /// supported; else "en".</summary>
    private static string ResolveLanguageTag()
    {
        string? saved = ReadSavedLanguage();
        if (saved is not null && IsSupported(saved)) return saved;

        return MatchOsLanguage(CultureInfo.InstalledUICulture);
    }

    /// <summary>Map an OS culture to one of our supported tags. Tries the exact tag (e.g. "pt-BR"), then
    /// our regional variants, then the two-letter neutral parent (e.g. "es-ES" → "es", "fr-FR" → "fr").
    /// Falls back to "en". Internal-visible for tests.</summary>
    internal static string MatchOsLanguage(CultureInfo os)
    {
        // 1. Exact match — handles tags we ship verbatim (e.g. "pt-BR", "pt-PT", "zh-Hant", "es-419").
        if (IsSupported(os.Name)) return os.Name;

        string two = os.TwoLetterISOLanguageName; // "es", "fr", "pt", "zh", "nb"/"nn"...

        // 2. Chinese: script (Hans/Hant) matters more than region. zh-CN/zh-SG → Hans, zh-TW/HK/MO → Hant.
        if (two == "zh")
        {
            if (os.Name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0) return "zh-Hant";
            if (os.Name.IndexOf("Hans", StringComparison.OrdinalIgnoreCase) >= 0) return "zh-Hans";
            return os.Name is "zh-TW" or "zh-HK" or "zh-MO" ? "zh-Hant" : "zh-Hans";
        }

        // 3. Portuguese: we ship pt-BR + pt-PT but no neutral "pt". Default neutral/unknown → pt-PT (European).
        if (two == "pt") return "pt-PT";

        // 4. Spanish: we ship neutral "es" (Spain) + "es-419" (Latin America). Map LatAm regions to es-419.
        if (two == "es") return IsLatinAmericanSpanish(os.Name) ? "es-419" : "es";

        // 5. Norwegian: Bokmål ("nb") and Nynorsk ("nn") both fall back to our "nb".
        if (two is "nb" or "nn" or "no") return "nb";

        // 6. Generic: try the two-letter neutral parent (es-ES→es, fr-FR→fr, de-DE→de, ja-JP→ja, ...).
        if (IsSupported(two)) return two;

        return "en";
    }

    /// <summary>True for Spanish locales of Latin America (anything except Spain), so they map to es-419.</summary>
    private static bool IsLatinAmericanSpanish(string name) =>
        name.StartsWith("es-", StringComparison.OrdinalIgnoreCase) &&
        !name.Equals("es-ES", StringComparison.OrdinalIgnoreCase);

    private static bool IsSupported(string tag) =>
        SupportedLanguages.Contains(tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>Read just the "Language" key from %AppData%\LuaToolsAmethyst\settings.json without spinning up
    /// the DI container (this runs before App is constructed).</summary>
    private static string? ReadSavedLanguage()
    {
        try
        {
            string path = Path.Combine(Services.AppDataMigrator.CurrentDirectory, "settings.json");
            if (!File.Exists(path)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Language", out var el) && el.ValueKind == JsonValueKind.String)
            {
                string? v = el.GetString();
                return string.IsNullOrWhiteSpace(v) ? null : v;
            }
        }
        catch (Exception ex) { LuaToolsGui.Services.AppLog.Log($"Program: language setting unreadable (falling back to OS language): {ex.GetType().Name}: {ex.Message}"); /* corrupt/missing → fall back to OS */ }
        return null;
    }
}
