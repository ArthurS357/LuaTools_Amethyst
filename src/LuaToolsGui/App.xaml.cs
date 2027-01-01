using System.Windows;
using System.Windows.Threading;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LuaToolsGui;

public partial class App : Application
{
    private readonly IHost _host;

    // True when the app was cold-started solely to run a silent install AND MinimizeToTray is off —
    // means we auto-exit after the balloon so we don't leave a ghost tray icon behind.
    private bool _exitAfterSilentInstall;

    private readonly System.Collections.Generic.List<System.Threading.RegisteredWaitHandle> _signalWaits = [];

    /// <summary>Where an unhandled exception is recorded, so a crash leaves evidence behind.</summary>
    private static readonly string CrashLogPath = System.IO.Path.Combine(
        AppDataMigrator.CurrentDirectory, "crash.log");

    /// <summary>
    /// Catch-all for exceptions nothing else handles. There was previously NO global handler of any kind:
    /// a throw on the UI thread, a faulted fire-and-forget task, or anything escaping the (async void)
    /// <see cref="OnStartup"/> took the process down with no message, no log and no trace — leaving a user
    /// with an app that simply vanishes on launch and a maintainer with nothing to go on.
    ///
    /// <para>
    /// Dispatcher exceptions are marked handled so a failure in one interaction doesn't kill the whole app;
    /// unobserved task exceptions likewise. Domain-level exceptions can't be cancelled — the process is
    /// already going down — but they are still logged on the way out.
    /// </para>
    /// </summary>
    private void WireGlobalExceptionHandling()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            LogCrash("Dispatcher", e.Exception);
            e.Handled = true; // keep the app alive; the failed action is already lost
            ShowCrashNotice(e.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("AppDomain", e.ExceptionObject as Exception);

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // The codebase fires a lot of `_ = SomethingAsync()`. Without this, a faulted one is silent.
            LogCrash("UnobservedTask", e.Exception);
            e.SetObserved();
        };
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            // Sanitize before writing. Some exception messages here are built from raw HTTP bodies —
            // AuthService throws $"Token exchange failed ({code}): {body}", and that body is Supabase's
            // token response, so an unsanitized crash log would leave live access/refresh tokens in a
            // plain-text file in the user's roaming profile. See LogSanitizer.
            string detail = LogSanitizer.SanitizePath(ex?.ToString() ?? "(no exception)");

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CrashLogPath)!);
            System.IO.File.AppendAllText(CrashLogPath,
                $"[{AppLog.Stamp(DateTime.Now)}] {source}: {detail}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* the crash logger must never itself throw */ }
    }

    /// <summary>Tell the user something went wrong and where the details are. Best-effort — if the UI is
    /// too far gone to show a toast, the log write above already happened.</summary>
    private void ShowCrashNotice(Exception ex)
    {
        if (!ClaimCrashNotice(DateTime.UtcNow)) return;

        try
        {
            // Sanitized for the same reason as the log — this text is shown on screen and can be
            // screenshotted into a bug report.
            var toast = _host.Services.GetRequiredService<ToastService>();
            toast.Show("LuaTools", $"{ex.GetType().Name}: {LogSanitizer.SanitizePath(ex.Message)}", error: true);
        }
        catch { /* no UI available */ }
    }

    private static DateTime _lastCrashNotice = DateTime.MinValue;

    /// <summary>One crash toast per <see cref="CrashNoticeQuiet"/>. A broken template throws on every
    /// layout pass or hover — 7 in one second when Depots failed to load — and the snackbar QUEUES them, so
    /// a 3 s toast read as one that never went away. Every exception is still logged.</summary>
    internal static bool ClaimCrashNotice(DateTime now)
    {
        if (now - _lastCrashNotice < CrashNoticeQuiet) return false;
        _lastCrashNotice = now;
        return true;
    }

    internal static readonly TimeSpan CrashNoticeQuiet = TimeSpan.FromSeconds(10);

    public App()
    {
        WireGlobalExceptionHandling();

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<SettingsService>();
                services.AddSingleton<CacheService>();
                services.AddSingleton<SteamService>();
                services.AddSingleton<SteamAppListCache>();
                services.AddSingleton<SteamAppInfoCache>();
                services.AddSingleton<CoverCache>();
                services.AddSingleton<ToastService>();
                services.AddSingleton<InsecureTransportNotice>();
                services.AddSingleton<SteamDepotInfo>();
                services.AddSingleton<LuaVault>();
                services.AddSingleton<Services.AppInfo.LaunchModStore>();
                services.AddSingleton<Services.AppInfo.LaunchOptionsService>();
                services.AddSingleton<LuaInstaller>();
                services.AddSingleton<Services.Backups.ManifestBackupService>();
                services.AddSingleton<SteamLibraryService>();
                services.AddSingleton<GameCleanupService>();
                services.AddSingleton<DepotCacheMigrationService>();
                services.AddSingleton<DenuvoFixService>();
                services.AddSingleton<SteamGameLauncher>();
                services.AddSingleton<GithubProxy>();
                services.AddSingleton<DownloadNotice>();
                services.AddSingleton<HardwareAppIdService>();
                services.AddSingleton<SteamlessService>();
                services.AddSingleton<DepotDownloaderService>();
                // Install record + removal: registered before everything that takes them as deps.
                services.AddSingleton<InstallManifestService>();
                services.AddSingleton<UnlockerService>();
                services.AddSingleton<PluginRemovalService>();
                // Mode uninstall is its own type so UnlockerService and PluginRemovalService stay acyclic —
                // the second already depends on the first. See ModeRemovalService.
                services.AddSingleton<ModeRemovalService>();
                services.AddSingleton<PluginInstallerService>();
                services.AddSingleton<AmethystToolService>();
                services.AddSingleton<AmethystHealthScanService>();
                services.AddTransient<DropInstallViewModel>(); // one per page (Home, Add)
                services.AddSingleton<AuthService>();
                services.AddSingleton<LuaToolsApiClient>();
                services.AddSingleton<HubcapService>();
                services.AddSingleton<UpdateService>();
                // The app-wide download queue. Registered before every page and service that enqueues into
                // it, and started as a hosted service so the persisted history is loaded and anything left
                // in flight at shutdown is recorded as cancelled rather than vanishing.
                // Keep it the FIRST hosted service: hosts stop in reverse, so it stops last — reached
                // synchronously on the UI thread from OnExit as long as the later ones stop synchronously.
                services.AddSingleton<Services.Downloads.DownloadQueue>();
                services.AddHostedService(sp => sp.GetRequiredService<Services.Downloads.DownloadQueue>());
                services.AddSingleton<Services.Downloads.ManifestJobFactory>();
                // Hook loader infrastructure
                services.AddSingleton<PluginAddService>();
                services.AddSingleton<HttpServerService>();
                services.AddHostedService(sp => sp.GetRequiredService<HttpServerService>());
                // Also resolvable as a plain singleton (not just IHostedService) so PluginInstallerService
                // can call ReloadPluginFilesAsync() after install/uninstall — same pattern as HttpServerService.
                services.AddSingleton<CefInjectorService>();
                services.AddHostedService(sp => sp.GetRequiredService<CefInjectorService>());
                services.AddSingleton<DownloadViewModel>();
                services.AddSingleton<DownloadsViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<Services.Backups.BackupService>();
                services.AddSingleton<BackupCleanupViewModel>();
                services.AddSingleton<ManifestBackupViewModel>();
                services.AddSingleton<ManageViewModel>();
                services.AddSingleton<BuildsViewModel>();
                services.AddTransient<GameCleanupDialogViewModel>();
                services.AddTransient<LaunchOptionsViewModel>(); // one per dialog
                services.AddTransient<LaunchOverridesViewModel>(); // one per dialog
                services.AddSingleton<Services.Backups.SaveBackupService>();
                services.AddSingleton<Services.Backups.ChangeSnapshot>();
                services.AddTransient<SaveBackupViewModel>(); // one per dialog
                services.AddSingleton<HomeViewModel>();
                // Registered before ModeViewModel, which now hosts the AmethystTool card.
                services.AddSingleton<AmethystToolViewModel>();
                services.AddSingleton<ModeViewModel>();
                services.AddSingleton<FixesViewModel>();
                services.AddSingleton<PluginViewModel>();
                services.AddSingleton<GamesHubViewModel>();
                services.AddSingleton<VaultBrowserViewModel>();
                services.AddSingleton<BackupToolsViewModel>();
                services.AddSingleton<ExtensionsViewModel>();
                services.AddSingleton<AboutViewModel>();
                services.AddSingleton<OnboardingViewModel>();
                services.AddSingleton<HealthScanViewModel>();
                services.AddSingleton<ActivityCenterViewModel>();
                services.AddSingleton<EngineToolsViewModel>();
                services.AddSingleton<MainViewModel>();
                // Pages resolved by NavigationView via the DI service provider.
                services.AddSingleton<HomeView>();
                services.AddSingleton<DownloadView>();
                services.AddSingleton<DownloadsView>();
                services.AddSingleton<ManageView>();
                services.AddSingleton<VaultView>();
                services.AddSingleton<GamesHubView>();
                services.AddSingleton<BuildsView>();
                services.AddSingleton<ModeView>();
                services.AddSingleton<FixesView>();
                services.AddSingleton<PluginView>();
                services.AddSingleton<ExtensionsView>();
                services.AddSingleton<AboutView>();
                services.AddSingleton<SettingsView>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    private UpdateService Updates => _host.Services.GetRequiredService<UpdateService>();

    // Guards RunUpdateFlowAsync so overlapping triggers (startup + the re-poke a DLL/Steam restart causes)
    // never run it concurrently — a second caller drops out immediately.
    private readonly System.Threading.SemaphoreSlim _updateFlowGate = new(1, 1);

    /// <summary>
    /// Warn when Steam has overwritten launch options we'd applied, and offer to put them back.
    ///
    /// <para>
    /// Steam rebuilds appinfo.vdf from PICS on login, app updates and store browsing — it did so twice
    /// while this feature was being written — so an applied edit is not permanent. Re-applying is offered
    /// but never automatic: it closes Steam, which is not something to do behind the user's back at
    /// startup. Costs nothing when no launch options have been edited (the store short-circuits on empty).
    /// </para>
    /// </summary>
    private async Task CheckLaunchOptionDriftAsync()
    {
        try
        {
            var launch = _host.Services.GetRequiredService<Services.AppInfo.LaunchOptionsService>();
            if (launch.Store.IsEmpty) return;

            // Indexing the ~373 MB cache takes a couple of seconds — never on the UI thread.
            var drifted = await Task.Run(launch.FindDrifted);
            if (drifted.Count == 0) return;

            var toast = _host.Services.GetRequiredService<ToastService>();
            Dispatcher.Invoke(() => toast.ShowAction(
                LuaToolsGui.Resources.Strings.Launch_Drift_Title,
                string.Format(LuaToolsGui.Resources.Strings.Launch_Drift_Body, drifted.Count),
                LuaToolsGui.Resources.Strings.Launch_Drift_Action,
                () => _ = ReapplyDriftedAsync(launch, drifted, toast)));
        }
        catch
        {
            // Cache locked/unreadable — nothing actionable, and this must never block startup.
        }
    }

    /// <summary>
    /// The drift notice's "Re-apply" button: confirm, then write the staged edits back into appinfo.
    ///
    /// <para>
    /// The write runs OFF the UI thread. Unlike the launch-options dialog — which is modal, so its own
    /// synchronous apply merely blocks a window that's already blocking — this fires with the main window
    /// live, and <c>Apply</c> indexes a ~373 MB file, copies a backup and rewrites it. On the UI thread
    /// that's a multi-second freeze of the whole app.
    /// </para>
    /// </summary>
    private static async Task ReapplyDriftedAsync(
        Services.AppInfo.LaunchOptionsService launch, IReadOnlyList<int> drifted, ToastService toast)
    {
        // Same wording as the dialog's own prompt — closing Steam should never read as a different
        // decision depending on where it was triggered from.
        if (MessageBox.Show(
                LuaToolsGui.Resources.Strings.Launch_ApplyNow_Body,
                LuaToolsGui.Resources.Strings.Launch_ApplyNow_Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        var result = await Task.Run(() => launch.Reapply(drifted));

        if (result.Ok)
            toast.Show(LuaToolsGui.Resources.Strings.Launch_Title,
                result.SteamWasRunning
                    ? LuaToolsGui.Resources.Strings.Launch_Applied_Restarted
                    : LuaToolsGui.Resources.Strings.Launch_Applied);
        else
            toast.Show(LuaToolsGui.Resources.Strings.Launch_Title,
                string.Format(LuaToolsGui.Resources.Strings.Launch_ApplyFailed, result.Error), error: true);
    }

    /// <summary>
    /// One AmethystTool release lookup at startup, ONLY when it is installed (nothing to update otherwise, so
    /// no request). It is the same lookup the Mode card makes on open, made earlier: the card then reuses the
    /// cached release. The result reaches the Extensions dot through UpdateAvailabilityChanged; offline or
    /// rate-limited reads as "no update", never as an error.
    /// </summary>
    private async Task WarmAmethystToolStatusAsync()
    {
        try
        {
            var amethyst = _host.Services.GetRequiredService<AmethystToolService>();
            if (amethyst.IsInstalledLocally())
                await amethyst.GetStatusAsync();
        }
        catch (Exception ex) { AppLog.Log($"startup: AmethystTool status warm-up failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>
    /// Runs the 100% offline local health scan (Steam build × AmethystTool v1.8.7 × engine logs) in the
    /// background after the startup Steam flow settles, never racing Steam shutdown/relaunch or overlapping
    /// onboarding, Startup Guard prompts, or open in-page modals.
    /// </summary>
    private async Task RunStartupHealthScanAsync(
        MainWindow window,
        MainViewModel main,
        HealthScanViewModel healthScan,
        Task startupSteamFlow)
    {
        try
        {
            await startupSteamFlow;

            var cache = _host.Services.GetRequiredService<CacheService>();
            bool isBlocked() =>
                main.Onboarding.IsOpen
                || main.IsKeyboardShortcutsOpen
                || System.Windows.Interop.ComponentDispatcher.IsThreadModal
                || !cache.OnboardingComplete
                || window.HasAnyOpenInPageOverlay();

            // Wait until first-run onboarding completes before scanning so fresh installs do not
            // store a pre-onboarding report; re-scan quietly once onboarding finishes.
            await AfterOnboardingAsync(main, cache, () => healthScan.RunStartupScanAsync(isBlocked));
        }
        catch (Exception ex)
        {
            AppLog.Log($"startup: local health scan failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Back up whatever an earlier session missed (drive offline, app closed mid-backup), once the
    /// startup Steam flow has settled and never on top of onboarding. Nothing happens while backup is off.</summary>
    private async Task RunStartupManifestBackupAsync(MainViewModel main, Task startupSteamFlow, bool windowShown)
    {
        try
        {
            await startupSteamFlow;
            var backups = _host.Services.GetRequiredService<Services.Backups.ManifestBackupService>();
            if (!backups.IsConfigured) return;
            await AfterOnboardingAsync(main, _host.Services.GetRequiredService<CacheService>(), async () =>
            {
                // Names for new backups. Only with the window up, where Home loads the list anyway and this joins
                // that load: a tray start must not gain a network request.
                if (windowShown) await _host.Services.GetRequiredService<SteamAppListCache>().EnsureLoadedAsync();
                // Off the UI thread: probing an offline network share can block for its whole timeout.
                await Task.Run(backups.CatchUpAsync);
            });
        }
        catch (Exception ex)
        {
            AppLog.Log($"startup: manifest backup pass failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Run <paramref name="run"/> now, or once first-run onboarding completes.</summary>
    private static Task AfterOnboardingAsync(MainViewModel main, CacheService cache, Func<Task> run)
    {
        if (!main.Onboarding.IsOpen && cache.OnboardingComplete) return run();

        void OnOnboardingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(OnboardingViewModel.IsOpen)
                && !main.Onboarding.IsOpen
                && cache.OnboardingComplete)
            {
                main.Onboarding.PropertyChanged -= OnOnboardingChanged;
                _ = run();
            }
        }
        main.Onboarding.PropertyChanged += OnOnboardingChanged;
        return Task.CompletedTask;
    }

    /// <summary>Set by OnStartup to <see cref="RunUpdateFlowAsync"/> so non-UI callers (e.g. the
    /// /check-updates HTTP handler) can run the exact same update flow instead of a divergent one.</summary>
    internal static Func<Task>? RunUpdateFlow;

    /// <summary>The Steam-open update flow (fully silent): update the APP first, unconditionally, before
    /// ever touching the plugin — then, once the running app is guaranteed current, check/apply a plugin
    /// update against it. Called on a loader (--tray-locked) launch and on the Steam-open re-check poke;
    /// safe to call repeatedly.
    /// <para>
    /// App-before-plugin is load-bearing, not just tidy ordering: the app and plugin are NOT independently
    /// safe to update out of order whenever a plugin release changes something the app's own compiled code
    /// depends on (e.g. <see cref="Services.CefInjectorService"/>'s CDP port is a compile-time constant —
    /// an old app build talking to a freshly-updated plugin that moved the port simply can't connect, and
    /// won't self-heal until the app itself happens to update, which is not guaranteed to land in the same
    /// pass: the app and plugin ship from separate repos on separate cadences, so one can succeed while the
    /// other fails/lags). Restarting into the latest app FIRST, before it goes anywhere near a plugin
    /// update, means whatever the plugin changes is always applied by a process that already understands
    /// it.
    /// </para></summary>
    private async Task RunUpdateFlowAsync()
    {
        if (!_updateFlowGate.Wait(0)) return; // another run already in progress
        try
        {
            // 1) Stage + immediately apply any app update, before touching the plugin at all.
            //    ApplyAndRestart() terminates this process; the relaunched instance (launched with
            //    --tray-locked) re-enters this same flow via OnStartup once it's already current, so this
            //    run's job ends here — there is nothing safe left for THIS process to do.
            try { await Updates.CheckAndStageAsync(); } catch (Exception ex) { AppLog.Log($"startup: app-update check failed: {ex.GetType().Name}: {ex.Message}"); /* offline / not installed */ }
            if (Updates.HasStagedUpdate)
            {
                Dispatcher.Invoke(() => Updates.ApplyAndRestart(new[] { "--minimized", "--tray-locked" }));
                return;
            }

            // 2) No app update pending — safe to check/apply a plugin update against this (already-current) app.
            // F-01: only through AutoUpdateAsync, which owns the PluginAutoUpdate gate. This used to call
            // GetStatusAsync/InstallAsync inline and swapped the Steam-root DLL without opt-in.
            try
            {
                await _host.Services.GetRequiredService<PluginInstallerService>().AutoUpdateAsync(
                    beforeInstall: st =>
                    {
                        if (st.DllMatches) return;
                        var t = _host.Services.GetRequiredService<ToastService>();
                        Dispatcher.Invoke(() => t.Show("LuaTools", LuaToolsGui.Resources.Strings.App_Toast_UpdatingPlugin));
                    });
            }
            catch (Exception ex) { AppLog.Log($"startup: plugin update flow failed (retry next Steam-open): {ex.GetType().Name}: {ex.Message}"); /* offline / install error — retry next Steam-open */ }
        }
        finally { _updateFlowGate.Release(); }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // LiveSetting is only metadata in WPF; this makes every live TextBlock actually announce its changes.
        Themes.LiveRegion.Register();

        // `async void`: an exception escaping this override cannot be observed by anyone and used to take
        // the process down silently — the app just never appeared. Route it somewhere visible instead.
        try
        {
            await StartupAsync();
        }
        catch (Exception ex)
        {
            LogCrash("OnStartup", ex);
            MessageBox.Show(
                string.Format(LuaToolsGui.Resources.Strings.App_StartupFailed, LogSanitizer.SanitizePath(ex.Message), CrashLogPath),
                "LuaTools", MessageBoxButton.OK, MessageBoxImage.Error);
            Quit(1);
        }
    }

    /// <summary>
    /// Pushes the amethyst accent into WPF-UI's own accent slots (see Themes/Colors.xaml for the palette
    /// and its contrast measurements).
    /// <para>
    /// Themes/Colors.xaml only reaches the markup this app writes itself. Everything drawn by the WPF-UI
    /// control templates — the NavigationView selection pill, Primary buttons, ToggleSwitch, ProgressRing,
    /// text carets and focus visuals — resolves its colour from WPF-UI's four accent resources instead, and
    /// by default those are the Windows personalisation colour, which is usually blue. Without this call
    /// the app would be two-toned: purple where we paint, whatever the user's Windows accent happens to be
    /// everywhere else.
    /// </para>
    /// <para>
    /// The explicit four-colour overload is used rather than the (accent, theme) one so the ramp is ours
    /// and not a runtime tint of a single seed. Order is (systemAccent, primary, secondary, tertiary); on a
    /// dark theme WPF-UI paints accent TEXT and thin strokes with the primary slot, so that slot gets the
    /// light 400 weight (7.2:1 on the app background) while the saturated 600 stays on filled surfaces
    /// where it sits under white text at 5.7:1.
    /// </para>
    /// <para>
    /// The four colours are READ FROM Themes/Colors.xaml rather than written here, so the palette has one
    /// source of truth. They used to be duplicated as hex literals in this method, which meant editing the
    /// dictionary silently left WPF-UI's controls on the old accent.
    /// </para>
    /// </summary>
    /// <summary>The accent currently painted. Read by <see cref="VerifyAccentApplied"/>, which has to
    /// check against whatever the user picked rather than against violet.</summary>
    private static Themes.AccentPalette _activeAccent = Themes.AccentPalette.Amethyst;

    /// <summary>
    /// Paint an accent ramp across both halves of the UI: WPF-UI's templated controls, via its accent
    /// manager, and the app's own <c>Accent*Brush</c> tokens, by mutating them in place.
    ///
    /// <para>
    /// In-place mutation is what makes the switch live. Views bind these brushes with
    /// <c>{StaticResource}</c>, which resolves once at load and never looks again — but it resolves to the
    /// brush OBJECT, so changing that object's <c>Color</c> repaints every consumer. None of the accent
    /// brushes are frozen, which is precisely what leaves this door open; freezing one would make it
    /// silently stop following the setting.
    /// </para>
    /// </summary>
    internal static void ApplyAccentPalette(Themes.AccentPalette palette)
    {
        var soft = FindColor(palette.SoftKey);
        var primary = FindColor(palette.PrimaryKey);
        var border = FindColor(palette.BorderKey);
        var fill = FindColor(palette.FillKey);

        // A missing key means the palette dictionary did not load at all. Applying half a ramp would look
        // worse than leaving WPF-UI's default alone, and VerifyAccentApplied() reports it either way.
        if (soft is null || primary is null || border is null || fill is null)
        {
            LogThemeProblem($"Themes/Colors.xaml did not provide the '{palette.Id}' ramp primitives — " +
                            "accent not applied.");
            return;
        }

        _activeAccent = palette;

        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
            systemAccent: fill.Value,        // filled accent surfaces
            primaryAccent: primary.Value,    // accent text/icons on dark
            secondaryAccent: border.Value,   // borders, non-text UI
            tertiaryAccent: soft.Value);     // softest wash

        // Undo the one thing that call does which cannot be lived with. It does not repaint WPF-UI's nine
        // accent BRUSHES - it builds new ones and assigns them here, at the top level, where they are
        // frozen on arrival and where they outrank the palette. Every accent-painted control that had
        // already resolved one through {StaticResource} keeps holding the PREVIOUS object, so it keeps
        // painting the previous accent: the shell follows the switch and the middle of the window does
        // not. Dropping them lets resolution fall through to Themes/Colors.xaml, which declares the same
        // nine against {DynamicResource SystemAccentColor*} - unfrozen, stable in identity, and already
        // tracking the COLOUR entries the call above did update. See the block in Colors.xaml.
        DropAccentBrushOverrides();

        // Promote FIRST, then repaint. PromoteSurfaceOverrides copies values UP out of the merged
        // dictionaries into the top level; run after a repaint it would copy the XAML defaults back over
        // the palette that was just applied, which is precisely how a switch ends up needing a restart to
        // look right. Brushes are immune either way — promotion copies the object, and the repaint mutates
        // it — but the Color entries are values, and those would have been silently reverted.
        PromoteSurfaceOverrides();
        RepaintAccentBrushes(palette);
        RepaintTonalResources(palette);
    }

    /// <summary>
    /// Repaint everything the accent ramp does NOT cover: window, cards, dialogs, borders, body text, and
    /// WPF-UI's own templated surfaces.
    ///
    /// <para>
    /// Without this the setting only reached the eight <c>Accent*Brush</c> tokens — buttons, focus rings
    /// and a few icons — while every surface and every line of text stayed on the violet axis. The change
    /// was real but looked like it had not applied, which is the behaviour that got read as "needs a
    /// restart".
    /// </para>
    ///
    /// <para>
    /// Live for the same reason the accent switch already was: these are brush OBJECTS held by views that
    /// resolved them once, so mutating the object repaints its consumers. See
    /// <see cref="Themes.ThemeRepaint"/> for the part of that which cannot be done live.
    /// </para>
    /// </summary>
    private static void RepaintTonalResources(Themes.AccentPalette palette)
    {
        if (Current is null) return;

        try
        {
            var resolve = new Themes.DictionaryColors(Current.Resources);
            Themes.ThemeRepaint.Apply(Current.Resources, palette.SurfaceColors(resolve));
            Themes.ThemeRepaint.Apply(Current.Resources, palette.ShellColors(resolve));

            // WPF-UI's own accent brushes. Must run AFTER DropAccentBrushOverrides has taken the frozen
            // top-level copies out, or the lookup finds those and repaints something nothing is holding.
            Themes.ThemeRepaint.Apply(Current.Resources, palette.WpfUiAccentColors(resolve));

            // The rest of WPF-UI's accent-derived brushes (Primary button, toggle, focus border, links…):
            // the nine above are not all of them, and the others do not follow the colour entries once a
            // template has used them. Repainted by the ramp colour they hold.
            var retint = palette.RetintMap(resolve);
            foreach (var wpfUi in Current.Resources.MergedDictionaries.OfType<Wpf.Ui.Markup.ThemesDictionary>())
                Themes.ThemeRepaint.Retint(wpfUi, retint);
        }
        catch (KeyNotFoundException ex)
        {
            // A ramp primitive is missing from Colors.xaml. The accent half has already been applied, so
            // the app is usable and in-brand; log the real cause rather than leaving a half-tinted UI
            // unexplained.
            LogThemeProblem($"tonal repaint for '{palette.Id}' incomplete: {ex.Message}");
        }
    }

    /// <summary>Push the palette into the app's own accent brushes. Silent about a brush it cannot find:
    /// the ramp is already applied to WPF-UI by this point, and the theme guard reports the real
    /// failure — a missing token here would only add noise to the same diagnosis.</summary>
    private static void RepaintAccentBrushes(Themes.AccentPalette palette)
    {
        if (Current is null) return;

        Themes.ThemeRepaint.Apply(Current.Resources, palette.BrushColors(new Themes.DictionaryColors(Current.Resources)));
    }

    /// <summary>Look up a <see cref="System.Windows.Media.Color"/> resource, or null if absent/wrong type.</summary>
    private static System.Windows.Media.Color? FindColor(string key) =>
        Current?.TryFindResource(key) is System.Windows.Media.Color c ? c : null;

    /// <summary>
    /// Confirms the amethyst accent actually reached WPF-UI, and says so loudly if it did not.
    ///
    /// <para>
    /// WHY THIS EXISTS: the theme depends on WPF-UI's internal resource KEY NAMES
    /// (<c>SystemAccentColorPrimary</c> and the surface keys in Themes/Colors.xaml). Those names are not a
    /// public contract. If a WPF-UI upgrade renames or restructures them, nothing fails to compile and
    /// nothing throws — the overrides simply stop matching and the app quietly reverts to grey chrome with
    /// the user's Windows accent. That is precisely the kind of regression that ships unnoticed, so it is
    /// checked at startup instead.
    /// </para>
    ///
    /// <para>
    /// Cost is one dictionary lookup and one colour comparison, after the window is up.
    /// </para>
    ///
    /// <para>
    /// TO REVALIDATE AFTER A WPF-UI UPGRADE: run the app once. A silent start means the accent still
    /// applies. If the warning fires, re-dump WPF-UI's dictionary to find the new key names — merge
    /// <c>Wpf.Ui.Markup.ThemesDictionary</c> in a throwaway console app, call
    /// <c>ApplicationAccentColorManager.Apply(...)</c> first (enumeration throws on
    /// <c>SystemAccentColorPrimary</c> otherwise), then enumerate every <c>Color</c>/<c>SolidColorBrush</c>
    /// entry — and update <see cref="PromoteSurfaceOverrides"/> plus the Layer 3 block of
    /// Themes/Colors.xaml to match. See docs/CHANGELOG.md.
    /// </para>
    /// </summary>
    private void VerifyAccentApplied()
    {
        // WPF-UI's accent manager writes this key; it is what its templates resolve against on a dark
        // theme, so it is the single most representative thing to assert.
        const string AccentKey = "SystemAccentColorPrimary";

        // Against the ACTIVE ramp, not violet: the accent is user-selectable, so hardcoding the identity
        // colour here would make the guard cry wolf for every user who picked green or red.
        var expected = FindColor(_activeAccent.PrimaryKey);
        var actual = FindColor(AccentKey);

        if (expected is not null && actual == expected) return; // theme intact — the normal path

        string detail = actual is null
            ? $"'{AccentKey}' is missing from the merged resources"
            : $"'{AccentKey}' is {actual} but the palette expects {expected?.ToString() ?? "<unresolved>"}";

        LogThemeProblem($"accent override did not apply: {detail}. A WPF-UI upgrade most likely renamed " +
                        "its accent/surface resource keys — see App.VerifyAccentApplied for how to remap.");

        // Non-blocking: a wrong-looking theme must never stop the user from using the app.
        try
        {
            _host.Services.GetRequiredService<ToastService>()
                 .Show(LuaToolsGui.Resources.Strings.Theme_Guard_Title,
                       LuaToolsGui.Resources.Strings.Theme_Guard_Body, error: true);
        }
        catch { /* toast presenter not ready — the crash.log entry is the durable record */ }
    }

    /// <summary>
    /// Warn, non-blockingly, when the running binary does not identify itself as LuaTools Amethyst.
    ///
    /// <para>
    /// The fork and the official build share an executable name, an install location and a settings
    /// folder, so replacing one with the other leaves nothing visible to say it happened — while quietly
    /// restoring telemetry and the DonateKeys upload. See <see cref="BuildIdentity"/> for why this is a
    /// positive marker check rather than a hunt for upstream artefacts, and for its limits.
    /// </para>
    ///
    /// <para>
    /// TO TEST: build with <c>&lt;Product&gt;</c> changed to anything else in LuaToolsGui.csproj and
    /// launch — the toast appears and a <c>BUILD:</c> line lands in crash.log. Restore it and the app is
    /// silent again. On a normal Amethyst build this method does nothing at all.
    /// </para>
    /// </summary>
    private static void VerifyBuildIdentity(ToastService toast)
    {
        if (BuildIdentity.Current() == BuildKind.Amethyst) return; // the normal path

        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CrashLogPath)!);
            System.IO.File.AppendAllText(CrashLogPath,
                $"[{AppLog.Stamp(DateTime.Now)}] BUILD: this binary does not identify as " +
                $"'{BuildIdentity.AmethystProductMarker}' — it may be an official LuaTools build, which " +
                $"ships telemetry and the DonateKeys upload.{Environment.NewLine}");
        }
        catch { /* the toast below is the fallback */ }

        try
        {
            toast.Show(LuaToolsGui.Resources.Strings.Build_NotFork_Title,
                       LuaToolsGui.Resources.Strings.Build_NotFork_Body, error: true);
        }
        catch { /* presenter not ready — the crash.log line is the durable record */ }
    }

    /// <summary>Record a theme problem in crash.log, the file users are already asked to send.</summary>
    private static void LogThemeProblem(string message) => AppendDiagnostic("THEME", message);

    /// <summary>A startup step that failed without being fatal — the Steam open/close flow. Recorded so
    /// "it did not close Steam" is diagnosable, but never surfaced as a crash.</summary>
    private static void LogStartupProblem(string message) => AppendDiagnostic("STARTUP", message);

    /// <summary>Append a tagged line to the crash log. Shared by the non-fatal diagnostics above so they
    /// land in one file with one format; never throws, because a logger that can fail does so exactly
    /// when something is already going wrong.</summary>
    private static void AppendDiagnostic(string tag, string message)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CrashLogPath)!);
            System.IO.File.AppendAllText(CrashLogPath,
                $"[{AppLog.Stamp(DateTime.Now)}] {tag}: {LogSanitizer.SanitizePath(message)}{Environment.NewLine}");
        }
        catch { /* logging a non-fatal problem must never itself break startup */ }
    }

    /// <summary>
    /// Re-homes the WPF-UI surface overrides from Themes/Colors.xaml into the TOP LEVEL of
    /// Application.Resources.
    /// <para>
    /// A resource lookup checks a dictionary's own entries BEFORE its merged dictionaries, so an entry
    /// sitting directly in Application.Resources outranks every merged dictionary — including WPF-UI's.
    /// </para>
    /// <para>
    /// This reaches the card/control/layer fills. Confirmed by arithmetic on a real render rather than by
    /// eye: cards measured #353436 over a #272727 base, which is exactly this palette's #12EDE9FE overlay
    /// (predicted #353536) and not WPF-UI's stock #0DFFFFFF (predicted #323232).
    /// </para>
    /// <para>
    /// COLOURS ONLY — see the comment on the key list for why promoting a brush here would break every
    /// theme switch after the first.
    /// </para>
    /// <para>
    /// It does NOT reach the window shell. ApplicationBackgroundBrush and the NavigationView background
    /// are painted through WPF-UI's own template path, which resolves them inside its dictionary scope at
    /// parse time; no app-level override touches them. Those two are handled by setting the property
    /// directly on markup this app owns — see the root Grid's Background in MainWindow.xaml.
    /// </para>
    /// </summary>
    /// <summary>
    /// WPF-UI's accent brush keys, in the spelling <c>ApplicationAccentColorManager</c> writes them.
    ///
    /// <para>
    /// Verified against WPF-UI 4.3.0, which is pinned exactly for this kind of reason. A key that
    /// disappears from a later version simply stops being removed here, which is harmless; a key that is
    /// ADDED and not listed reintroduces the stale-accent bug for whatever it paints, which is why
    /// ThemeLiveSwitchTests asserts identity across a switch for every one of them rather than trusting
    /// this list to stay complete.
    /// </para>
    /// </summary>
    private static readonly string[] WpfUiAccentBrushKeys =
    [
        "SystemAccentBrush",
        "SystemFillColorAttentionBrush",
        "AccentTextFillColorPrimaryBrush",
        "AccentTextFillColorSecondaryBrush",
        "AccentTextFillColorTertiaryBrush",
        "AccentFillColorSelectedTextBackgroundBrush",
        "AccentFillColorDefaultBrush",
        "AccentFillColorSecondaryBrush",
        "AccentFillColorTertiaryBrush",
    ];

    /// <summary>
    /// Remove the frozen accent brushes <c>ApplicationAccentColorManager.Apply</c> just wrote at the top
    /// level, so lookups fall through to the mutable ones in Themes/Colors.xaml.
    ///
    /// <para>
    /// The mirror image of <see cref="PromoteSurfaceOverrides"/>: that one lifts COLOUR values up to the
    /// top level because value types must be found there, this one pushes BRUSH entries back down because
    /// reference types must not be replaced there. Both exist for the same underlying reason - a view
    /// resolves <c>{StaticResource}</c> once and then holds the object forever.
    /// </para>
    /// </summary>
    private static void DropAccentBrushOverrides()
    {
        var res = Current?.Resources;
        if (res is null) return;

        foreach (var key in WpfUiAccentBrushKeys)
            res.Remove(key);
    }

    private static void PromoteSurfaceOverrides()
    {
        var res = Current?.Resources;
        if (res is null) return;

        // COLOUR keys only. Brushes are deliberately NOT promoted, and that is load-bearing rather than an
        // omission: assigning a Freezable into Application.Resources FREEZES it, and a frozen brush can
        // never be repainted again. Promoting them used to cost nothing because every brush was frozen
        // anyway; now that the palette repaints brushes in place, promoting one kills the second and every
        // later theme switch — the first switch works, then the surface sticks. Measured, not theorised.
        //
        // Nothing is lost by leaving them out. Themes/Colors.xaml is merged LAST in App.xaml, and WPF
        // searches merged dictionaries in reverse, so our brush already outranks WPF-UI's copy of the same
        // key without any help. Colours are the only entries that genuinely need re-homing: they are value
        // types, so a consumer resolving one later must find ours rather than the merged grey.
        string[] overriddenKeys =
        [
            "ApplicationBackgroundColor",
            "SolidBackgroundFillColorBase",
            "SolidBackgroundFillColorBaseAlt",
            "SolidBackgroundFillColorSecondary",
            "SolidBackgroundFillColorTertiary",
            "SolidBackgroundFillColorQuarternary",
            "CardBackgroundFillColorDefault",
            "CardBackgroundFillColorSecondary",
            "ControlFillColorDefault",
            "ControlStrokeColorDefault",
            "LayerFillColorDefault",
            "LayerFillColorAlt",
        ];

        // Read the value out of our merged palette, then write it back as a top-level entry.
        // Iterate merged dictionaries in REVERSE: WPF-UI's theme is merged first and defines these same
        // keys, so a forward scan would find WPF-UI's grey and promote that — re-applying the very
        // values this is meant to replace. Last merged (Themes/Colors.xaml) wins, matching WPF's own
        // resolution order.
        var merged = Current!.Resources.MergedDictionaries;
        foreach (var key in overriddenKeys)
        {
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                if (!merged[i].Contains(key)) continue;
                res[key] = merged[i][key];
                break;
            }
        }
    }

    /// <summary>
    /// The launch sequence around Steam: close it, set up if there is setting up to do, offer it back.
    ///
    /// <para>
    /// What this replaces was not a sequence at all. Steam was left running while the first-run overlay
    /// appeared over it, and Steam was then stopped and restarted from inside whichever installer happened
    /// to run — so a returning user with everything installed got prompts that led nowhere, and a new user
    /// got a restart they were never told about. The order is now fixed and stated: stop, work, restart.
    /// </para>
    ///
    /// <para>
    /// Best-effort throughout. Every step here is about convenience, and none of it is worth taking the
    /// app down for — a failure leaves Steam exactly where the user can deal with it themselves.
    /// </para>
    /// </summary>
    private async Task RunStartupSteamFlowAsync(MainWindow window, MainViewModel main)
    {
        try
        {
            var cache = _host.Services.GetRequiredService<CacheService>();
            var settings = _host.Services.GetRequiredService<SettingsService>();
            var steam = _host.Services.GetRequiredService<SteamService>();
            var toasts = _host.Services.GetRequiredService<ToastService>();
            var unlocker = _host.Services.GetRequiredService<UnlockerService>();
            var amethyst = _host.Services.GetRequiredService<AmethystToolService>();
            var installer = _host.Services.GetRequiredService<PluginInstallerService>();

            // The engine is not pinned (decided 2026-11-08): naming the build on disk is what makes a report answerable.
            if (amethyst.IsInstalledLocally())
                AppLog.Log($"amethysttool: installed engine {amethyst.InstalledTag ?? "unknown (not installed by this app)"}");

            // Config Guard: if SelectedMode is null or unrecognized (e.g. cleared or overwritten by
            // upstream LuaTools), recover safely so onboarding never breaks and an existing AmethystTool
            // install keeps its default backend.
            string? recoveredMode = ActiveBackendPolicy.RecoverSelectedMode(
                settings.SelectedMode, amethyst.IsInstalledLocally());
            if (!string.Equals(recoveredMode, settings.SelectedMode, StringComparison.Ordinal))
            {
                AppLog.Log($"ConfigGuard: SelectedMode '{settings.SelectedMode ?? "<null>"}' was missing or unrecognized; restored to '{recoveredMode ?? "<null>"}'.");
                settings.SelectedMode = recoveredMode;
            }

            // AmethystTool and Custom count here too: neither is an UnlockerMode, so SelectedMode reads null
            // while they are active. Custom mode deliberately manages no Steam DLLs (nor requires the store-page
            // plugin), so a user who chose Custom must never be sent back through onboarding.
            bool toolsInstalled =
                unlocker.ActiveBackend == ActiveBackend.Custom
                || ((unlocker.SelectedMode is (UnlockerMode.OpenSteamTools or UnlockerMode.OpenSteamToolsNightly)
                     || unlocker.ActiveBackend == ActiveBackend.AmethystTool)
                    && installer.IsInstalledLocally());

            var plan = StartupPlan.Decide(
                SteamService.IsSteamRunning(), cache.OnboardingComplete, toolsInstalled);

            // Someone who is already set up has, in effect, been through setup. Recording that keeps it a
            // one-time decision, so switching mode later never brings the overlay back.
            if (!plan.ShowSetup) cache.OnboardingComplete = true;

            // Startup Guard: a Steam that is already up is ASKED about rather than closed silently. The
            // hook only attaches to a Steam LuaTools closed or started, so the user picks the way out.
            bool restartChosen = false;
            if (plan.CloseSteam)
            {
                var guard = await StartupGuard.RunAsync(
                    SteamService.IsSteamRunning, () => AskStartupGuardAsync(window));
                switch (guard)
                {
                    case StartupGuardOutcome.Exit:
                        Quit();
                        return;
                    case StartupGuardOutcome.ContinueAnyway:
                        toasts.Show(LuaToolsGui.Resources.Strings.Guard_Title,
                                    LuaToolsGui.Resources.Strings.Guard_ContinueWarning, error: true);
                        // Steam stays as it is: no stop, nothing to offer back. Setup (which does its own
                        // stop and start) still opens if it is due.
                        plan = plan with { CloseSteam = false, OfferReopen = false };
                        break;
                    case StartupGuardOutcome.Restart:
                        restartChosen = true;
                        break;
                }
            }

            if (plan.IsSilent) return;

            if (plan.CloseSteam)
            {
                toasts.Show(LuaToolsGui.Resources.Strings.Startup_Title,
                            LuaToolsGui.Resources.Strings.Startup_Steam_Closing);

                // allowKill: false — ASK first. Terminating the user's Steam without saying so is what the
                // app used to do on every path, and it is what costs them a clean client shutdown.
                var outcome = await Task.Run(() => steam.StopSteamGraceful(allowKill: false));

                if (outcome == SteamStopOutcome.StillRunning)
                {
                    bool force = Dispatcher.Invoke(() => MessageBox.Show(
                        window,
                        LuaToolsGui.Resources.Strings.Startup_Steam_Stubborn_Body,
                        LuaToolsGui.Resources.Strings.Startup_Steam_Stubborn_Title,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning,
                        MessageBoxResult.No) == MessageBoxResult.Yes);

                    if (!force)
                    {
                        // Steam stays up, so nothing that installs into it is safe and there is nothing to
                        // offer back. Setup still opens: the user can read it and act when they are ready.
                        toasts.Show(LuaToolsGui.Resources.Strings.Startup_Title,
                                    LuaToolsGui.Resources.Strings.Startup_Steam_LeftRunning, error: true);
                        if (plan.ShowSetup) Dispatcher.Invoke(() => main.Onboarding.IsOpen = true);
                        return;
                    }

                    outcome = await Task.Run(() => steam.StopSteamGraceful(allowKill: true));
                }

                if (outcome is SteamStopOutcome.ClosedGracefully or SteamStopOutcome.Killed)
                    toasts.Show(LuaToolsGui.Resources.Strings.Startup_Title,
                                LuaToolsGui.Resources.Strings.Startup_Steam_Closed);
            }

            if (plan.ShowSetup)
            {
                // The setup flow starts Steam itself once its installs finish, which is why the plan never
                // pairs ShowSetup with OfferReopen — two things launching Steam produces the "Steam is
                // already running" dialog.
                Dispatcher.Invoke(() => main.Onboarding.IsOpen = true);
                return;
            }

            if (plan.OfferReopen && restartChosen)
            {
                // "Restart Steam" was the user's own choice, so there is nothing left to offer: start it.
                if (!await Task.Run(steam.StartSteam))
                    toasts.Show(LuaToolsGui.Resources.Strings.Startup_Title,
                                LuaToolsGui.Resources.Strings.Startup_Steam_ReopenFailed, error: true);
            }
            else if (plan.OfferReopen)
                toasts.ShowAction(
                    LuaToolsGui.Resources.Strings.Startup_Title,
                    LuaToolsGui.Resources.Strings.Startup_Steam_Reopen_Body,
                    LuaToolsGui.Resources.Strings.Startup_Steam_Reopen_Action,
                    () => _ = Task.Run(() =>
                    {
                        if (!steam.StartSteam())
                            toasts.Show(LuaToolsGui.Resources.Strings.Startup_Title,
                                        LuaToolsGui.Resources.Strings.Startup_Steam_ReopenFailed, error: true);
                    }));
        }
        catch (Exception ex)
        {
            // Convenience, not correctness. Log it and leave Steam to the user.
            LogStartupProblem($"Steam flow failed: {LogSanitizer.Sanitize(ex)}");
        }
    }

    private static async Task<StartupGuardChoice> AskStartupGuardAsync(Window owner)
    {
        // Primary is the safe, recommended way out. The close button is "Exit", so Esc / the X quit
        // rather than silently pick the risky "continue".
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = LuaToolsGui.Resources.Strings.Guard_Title,
            Content = LuaToolsGui.Resources.Strings.Guard_Body,
            PrimaryButtonText = LuaToolsGui.Resources.Strings.Guard_Restart,
            SecondaryButtonText = LuaToolsGui.Resources.Strings.Guard_Continue,
            CloseButtonText = LuaToolsGui.Resources.Strings.Guard_Exit,
        };
        if (owner.IsVisible) box.Owner = owner;
        return await box.ShowDialogAsync() switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Primary => StartupGuardChoice.Restart,
            Wpf.Ui.Controls.MessageBoxResult.Secondary => StartupGuardChoice.ContinueAnyway,
            _ => StartupGuardChoice.Exit,
        };
    }

    /// <summary>The real startup sequence, split out of the <c>async void</c>
    /// <see cref="OnStartup"/> override so that its failures are actually catchable.</summary>
    private void WireCommandPalette(MainViewModel main, MainWindow window, SettingsViewModel settingsVm,
        ManageViewModel manage, BuildsViewModel builds, Action<long> openInManage)
    {
        var palette = main.Palette;
        var manifestBackups = _host!.Services.GetRequiredService<ManifestBackupViewModel>();
        var installer = _host.Services.GetRequiredService<LuaInstaller>();
        var appList = _host.Services.GetRequiredService<SteamAppListCache>();
        string page = LuaToolsGui.Resources.Strings.Palette_Kind_Page, action = LuaToolsGui.Resources.Strings.Palette_Kind_Action;

        void InBackups(Action run)
        {
            settingsVm.SelectedCategory = SettingsCategory.BackupMaintenance;
            window.NavigateToSettings();
            run();
        }

        palette.Commands = () =>
        [
            new(LuaToolsGui.Resources.Strings.Nav_Home, page, () => window.RootNavigation.Navigate(typeof(HomeView))),
            new(LuaToolsGui.Resources.Strings.Nav_Add, page, window.NavigateToAdd),
            new(LuaToolsGui.Resources.Strings.Nav_Manage, page, window.NavigateToManage),
            new(LuaToolsGui.Resources.Strings.Nav_Downloads, page, window.NavigateToDownloads),
            new(LuaToolsGui.Resources.Strings.Nav_Vault, page, window.NavigateToVault),
            new(LuaToolsGui.Resources.Strings.Nav_Builds, page, window.NavigateToBuilds),
            new(LuaToolsGui.Resources.Strings.Nav_Fixes, page, window.NavigateToFixes),
            new(LuaToolsGui.Resources.Strings.Nav_Extensions, page, window.NavigateToExtensions),
            new(LuaToolsGui.Resources.Strings.Nav_Settings, page, window.NavigateToSettings),
            new(LuaToolsGui.Resources.Strings.About_Nav, page, window.NavigateToAbout),
            new(LuaToolsGui.Resources.Strings.Palette_Action_ManifestBackup, action, () => InBackups(() => manifestBackups.BackupAllCommand.Execute(null))),
            new(LuaToolsGui.Resources.Strings.Palette_Action_VerifyVault, action, () => InBackups(() => manifestBackups.VerifyCommand.Execute(null))),
            new(LuaToolsGui.Resources.Strings.SaveBatch_Action, action, () => InBackups(() => manage.BackupTools?.BackupAllSavesCommand.Execute(null))),
            new(LuaToolsGui.Resources.Strings.Palette_Action_HealthScan, action, () => main.HealthScan.RunManualScanCommand.Execute(null)),
            new(LuaToolsGui.Resources.Strings.Activity_Open, action, () => main.Activity.OpenCommand.Execute(null)),
            new(LuaToolsGui.Resources.Strings.Nav_RestartSteam, action, () => main.RestartSteamCommand.Execute(null)),
            new(LuaToolsGui.Resources.Strings.Palette_Action_ToggleHeader, action, () =>
            {
                main.Games.ToggleHeaderCommand.Execute(null);
                window.NavigateToGames(main.Games.SelectedTab);
            }),
        ];
        palette.Games = () => [.. installer.InstalledAppIds()
            .Select(id => (id, appList.GetName(id) ?? id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(g => g.Item2, StringComparer.CurrentCultureIgnoreCase)];
        palette.OpenInManage = openInManage;
        palette.OpenInDepots = appId => { window.NavigateToBuilds(); _ = builds.SelectAppAsync(appId); };
    }

    private async Task StartupAsync()
    {
        // Applied with the default ramp first, so a failure before the host is up still renders in-brand.
        // Re-applied with the user's choice as soon as settings are readable, below — both run before any
        // window exists, so nothing is ever seen in the wrong colour.
        ApplyAccentPalette(Themes.AccentPalette.Amethyst);

        // Legacy cleanup: older builds staged downloads in ~/Downloads/LuaTools (they now stage in
        // %TEMP% and self-delete). Remove any leftovers from that user-visible folder, best-effort.
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            // Depot decryption keys a killed process left on disk. The normal path deletes them the moment
            // the download ends, so anything still here belongs to a session that did not exit cleanly.
            DepotDownloaderService.SweepKeyFiles();

            try
            {
                string legacy = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "LuaTools");
                if (System.IO.Directory.Exists(legacy)) System.IO.Directory.Delete(legacy, recursive: true);
            }
            catch { /* best effort — never block startup on cleanup */ }
        });

        await _host.StartAsync();

        // Now that settings are readable, switch to the accent the user actually chose. The default (Amethyst)
        // was applied above already: applying it twice repainted every accent brush a second time at startup.
        var chosenAccent = Themes.AccentPalette.FromId(_host.Services.GetRequiredService<SettingsService>().AccentColor);
        if (!ReferenceEquals(chosenAccent, Themes.AccentPalette.Amethyst))
            ApplyAccentPalette(chosenAccent);

        var main = _host.Services.GetRequiredService<MainViewModel>();
        var settingsVm = _host.Services.GetRequiredService<SettingsViewModel>();

        // A saved "Start with Windows" whose Run entry is missing is registered again. Off the UI thread and
        // swallowed inside, so a registry that refuses can neither delay nor break the start.
        var startupSettings = _host.Services.GetRequiredService<SettingsService>();
        _ = Task.Run(() => SettingsViewModel.ReconcileRunKey(startupSettings));

        // The accent, unlike the language, repaints live — no relaunch prompt. Fired by clicking a
        // palette swatch card in Settings → Appearance.
        settingsVm.ApplyAccentPalette = ApplyAccentPalette;

        // Changing the language needs a relaunch (x:Static resources resolve at parse time).
        settingsVm.RequestRestart = RelaunchApp;

        var window = _host.Services.GetRequiredService<MainWindow>();

        // The glass effect switches live, like the accent: the window re-applies its backdrop in place.
        settingsVm.ApplyGlass = enabled => Dispatcher.Invoke(() => window.ApplyGlass(enabled));

        // Turning off "Minimize to tray" while hidden in the tray → bring the window back.
        settingsVm.RequestShowWindow = () => Dispatcher.Invoke(window.RestoreFromTray);

        // Relaunching the app (single-instance) signals this event → surface the existing window and
        // check for any protocol URL a second instance wrote. AutoReset + executeOnlyOnce:false so it
        // keeps firing for every relaunch.
        if (Program.ShowWindowSignal is not null)
            _signalWaits.Add(System.Threading.ThreadPool.RegisterWaitForSingleObject(
                Program.ShowWindowSignal,
                (_, _) => Dispatcher.Invoke(() =>
                {
                    // A silent install relaunch stays headless — don't surface the window for it.
                    string? pending = ProtocolService.TryReadPending();
                    bool silent = pending is not null && ProtocolService.Parse(pending).Silent;
                    if (!silent)
                        window.RestoreFromTray();
                    if (pending is not null)
                        HandleProtocolUrl(pending);
                }),
                null, System.Threading.Timeout.Infinite, executeOnlyOnce: false));

        // A --tray-locked relaunch (the loader) signals this → enable close-to-tray for the session even if
        // this instance was started without the flag. Idempotent; keeps firing for every relaunch.
        if (Program.EnableTrayLockSignal is not null)
            _signalWaits.Add(System.Threading.ThreadPool.RegisterWaitForSingleObject(
                Program.EnableTrayLockSignal,
                (_, _) => Program.SessionTrayLock = true,
                null, System.Threading.Timeout.Infinite, executeOnlyOnce: false));

        // A --tray-locked relaunch (the loader on Steam-open) signals this → re-run the update flow so an
        // already-running app still updates when the user opens Steam. Guarded internally against overlap.
        if (Program.RecheckUpdatesSignal is not null)
            _signalWaits.Add(System.Threading.ThreadPool.RegisterWaitForSingleObject(
                Program.RecheckUpdatesSignal,
                (_, _) => _ = RunUpdateFlowAsync(),
                null, System.Threading.Timeout.Infinite, executeOnlyOnce: false));

        // Expose the same flow to non-UI callers (the /check-updates HTTP handler).
        RunUpdateFlow = RunUpdateFlowAsync;

        // Ask before LuaTools enables Steam's debug bridge. The service can't show UI itself (it runs on
        // background threads and during silent update), so it calls back here. Marshalled to the UI thread
        // and blocking, because the caller needs the answer before deciding whether to create the marker.
        _host.Services.GetRequiredService<PluginInstallerService>().ConfirmCdpExposure = () =>
            Dispatcher.Invoke(() => MessageBox.Show(
                window,
                LuaToolsGui.Resources.Strings.Cdp_Consent_Body,
                LuaToolsGui.Resources.Strings.Cdp_Consent_Title,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);

        // Disclose every Mode/Plugin artifact before it is applied, with a window to abort. Advisory, so it
        // resolves to "proceed" when the grace period runs out — the checks that actually protect the user
        // already ran and already refused anything they could not prove. See DownloadNotice.
        var toasts = _host.Services.GetRequiredService<ToastService>();
        _host.Services.GetRequiredService<DownloadNotice>().Present = (review, grace) =>
        {
            var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Dispatcher.Invoke(() => toasts.ShowAction(
                review.Title, review.Body, LuaToolsGui.Resources.Strings.Download_Notice_Cancel,
                () => decision.TrySetResult(false)));

            // Whichever happens first: the user cancels, or the window closes and the install continues.
            _ = Task.Delay(grace).ContinueWith(_ => decision.TrySetResult(true), TaskScheduler.Default);
            return decision.Task;
        };

        // Settings' own "Sign in with Discord" button → browser OAuth (unchanged).
        settingsVm.RequestSignIn = () => main.SignInCommand.ExecuteAsync(null);

        // Provider down before the browser opens: offer the way around the five-minute timeout. Every sign-in
        // entry point (nav pane, Settings, onboarding) goes through AuthService.SignInAsync, so this covers all.
        var auth = _host.Services.GetRequiredService<AuthService>();
        var onboardingVm = _host.Services.GetRequiredService<OnboardingViewModel>();
        auth.OpenManualCode = () => Dispatcher.Invoke(() =>
        {
            onboardingVm.IsOpen = false; // its overlay covers the whole window, Settings would be hidden behind it
            window.NavigateToSettings();
            settingsVm.RequestCodeFocus();
        });
        auth.AskWhenSignInCancelled = async () =>
        {
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Title = LuaToolsGui.Resources.Strings.App_DisplayName,
                Content = LuaToolsGui.Resources.Strings.Auth_SignInCancelled,
                PrimaryButtonText = LuaToolsGui.Resources.Strings.Auth_UseManualCode,
                SecondaryButtonText = LuaToolsGui.Resources.Strings.Auth_TryAgain,
                CloseButtonText = LuaToolsGui.Resources.Strings.Auth_Cancel,
            };
            return await box.ShowDialogAsync() switch
            {
                Wpf.Ui.Controls.MessageBoxResult.Primary => SignInCancelChoice.UseManualCode,
                Wpf.Ui.Controls.MessageBoxResult.Secondary => SignInCancelChoice.TryAgain,
                _ => SignInCancelChoice.Dismiss,
            };
        };
        auth.AskWhenProviderDown = async () =>
        {
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Title = LuaToolsGui.Resources.Strings.App_DisplayName,
                Content = LuaToolsGui.Resources.Strings.Auth_ProviderUnavailable,
                PrimaryButtonText = LuaToolsGui.Resources.Strings.Auth_TryAnyway,
                SecondaryButtonText = LuaToolsGui.Resources.Strings.Auth_UseManualCode,
                CloseButtonText = LuaToolsGui.Resources.Strings.Auth_Cancel,
            };
            return await box.ShowDialogAsync() switch
            {
                Wpf.Ui.Controls.MessageBoxResult.Primary => ProviderDownChoice.TryAnyway,
                Wpf.Ui.Controls.MessageBoxResult.Secondary => ProviderDownChoice.UseManualCode,
                _ => ProviderDownChoice.Cancel,
            };
        };

        // Guests hitting a protected action on other pages → navigate to Settings with context banner.
        Func<Task> navigateToSignIn = () =>
        {
            Dispatcher.Invoke(() =>
            {
                settingsVm.ShowLoginRequired(LuaToolsGui.Resources.Strings.Settings_LoginRequired);
                window.NavigateToSettings();
            });
            return Task.CompletedTask;
        };
        _host.Services.GetRequiredService<DownloadViewModel>().RequestSignIn = navigateToSignIn;
        _host.Services.GetRequiredService<FixesViewModel>().RequestSignIn = navigateToSignIn;
        var toast = _host.Services.GetRequiredService<ToastService>();
        toast.Attach(window.RootSnackbar); // wire the presenter before anything can raise a toast

        // Now that a toast can actually be shown, confirm the theme survived whatever version of WPF-UI
        // this build resolved against. Silent when everything is fine.
        VerifyAccentApplied();

        // Same idea, different subject: confirm the BINARY is the fork. Silent on an Amethyst build.
        VerifyBuildIdentity(toast);

        settingsVm.ReportError = message =>
            toast.Show(LuaToolsGui.Resources.Strings.Settings_Title, message, error: true);

        // Language changed → persistent toast offering an immediate relaunch.
        settingsVm.RequestRestartPrompt = () => Dispatcher.Invoke(() =>
            toast.ShowAction(
                LuaToolsGui.Resources.Strings.Lang_Changed_Title,
                LuaToolsGui.Resources.Strings.Lang_Changed_Body,
                LuaToolsGui.Resources.Strings.Lang_Changed_Restart,
                () => settingsVm.RequestRestart?.Invoke()));

        // App updates now apply silently via RunUpdateFlowAsync (restart-on-Steam-open, unconditionally
        // and before any plugin update), so no "Restart" prompt toast.
        var download = _host.Services.GetRequiredService<DownloadViewModel>();

        // Downloads page wiring. "Review" on an item waiting on the overwrite diff has to land the user on
        // the page that owns that overlay — the Add page — so both halves of the jump are set here.
        download.NavigateToAdd = () => Dispatcher.Invoke(window.NavigateToAdd);
        // The Add page's queued source rows link to the Downloads page, same as the Depots page's notice.
        download.NavigateToDownloads = () => Dispatcher.Invoke(window.NavigateToDownloads);
        _host.Services.GetRequiredService<DownloadsViewModel>().RevealItem = item =>
            Dispatcher.Invoke(() =>
            {
                if (item.Job.Kind is Services.Downloads.DownloadKind.DenuvoFix or Services.Downloads.DownloadKind.FixManifest)
                    window.NavigateToFixes();
                else
                    window.NavigateToAdd();
            });
        _host.Services.GetRequiredService<BuildsViewModel>().NavigateToDownloads =
            () => Dispatcher.Invoke(window.NavigateToDownloads);

        var manage = _host.Services.GetRequiredService<ManageViewModel>();

        // Manage page "Update" → go to the Add page pre-seeded with that appid.
        manage.NavigateToAdd = appId =>
            Dispatcher.Invoke(() => { window.NavigateToAdd(); download.SeedSearch(appId); });

        // Manage flyout "Manage Build" → go to the Builds page with that game selected.
        var builds = _host.Services.GetRequiredService<BuildsViewModel>();
        manage.NavigateToBuilds = appId =>
            Dispatcher.Invoke(() => { window.NavigateToBuilds(); _ = builds.SelectAppAsync(appId); });

        // Consolidated game cleanup / uninstall dialogs (Manage: 4 scopes; Depots: 3 scopes).
        var cleanup = _host.Services.GetRequiredService<GameCleanupService>();
        manage.OpenCleanupDialog = (appId, name) => Dispatcher.Invoke(() =>
        {
            var dialog = new GameCleanupDialog(
                _host.Services.GetRequiredService<GameCleanupDialogViewModel>(),
                appId, name, GameCleanupDialogMode.Manage)
            { Owner = window };
            return Task.FromResult(dialog.ShowDialog() == true ? dialog.Outcome : null);
        });
        builds.ConfirmRemoveGame = (name, appId) => Dispatcher.Invoke(() =>
            new RemoveGameDialog(name, appId) { Owner = window }.ShowDialog() == true);
        Func<ConfirmRequest, bool> confirm = request => Dispatcher.Invoke(() =>
            new RemoveGameDialog(request) { Owner = window }.ShowDialog() == true);
        builds.Confirm = confirm;
        manage.Confirm = confirm;
        _host.Services.GetRequiredService<DownloadsViewModel>().Confirm = confirm;
        _host.Services.GetRequiredService<HomeViewModel>().Confirm = confirm;
        _host.Services.GetRequiredService<PluginViewModel>().Confirm = confirm;
        _host.Services.GetRequiredService<BackupCleanupViewModel>().Confirm = confirm;
        _host.Services.GetRequiredService<VaultBrowserViewModel>().Confirm = confirm;
        builds.OpenCleanupDialog = (appId, name) => Dispatcher.Invoke(() =>
        {
            var dialog = new GameCleanupDialog(
                _host.Services.GetRequiredService<GameCleanupDialogViewModel>(),
                appId, name, GameCleanupDialogMode.Depots)
            { Owner = window };
            return Task.FromResult(dialog.ShowDialog() == true ? dialog.Outcome : null);
        });

        // Manage flyout "Launch options…" → modal editor over Steam's appinfo cache.
        manage.OpenLaunchOptions = (appId, name) => Dispatcher.Invoke(() =>
        {
            var dialog = new LaunchOptionsDialog(
                _host.Services.GetRequiredService<LaunchOptionsViewModel>(), appId, name)
            { Owner = window };
            dialog.ShowDialog();
        });

        // Manage "All launch overrides" → every edited game, with Restore all.
        manage.OpenLaunchOverrides = () => Dispatcher.Invoke(() =>
            new LaunchOverridesDialog(_host.Services.GetRequiredService<LaunchOverridesViewModel>())
            { Owner = window }.ShowDialog());

        // Manage "Save backup…" → list/create/restore/delete the game's userdata zips.
        var saveBackups = _host.Services.GetRequiredService<Services.Backups.SaveBackupService>();
        manage.DetectSaveNames = saveBackups.DetectNames;
        manage.LastSaveBackup = saveBackups.LastBackupUtc;
        manage.BackupTools = _host.Services.GetRequiredService<BackupToolsViewModel>();
        var activity = _host.Services.GetRequiredService<ActivityCenterViewModel>();
        activity.RevealExport = path => { try { SteamService.RevealInExplorer(path); } catch (Exception ex) { AppLog.Log($"diagnostics: could not reveal the file: {ex.GetType().Name}"); } };
        manage.BackupTools.OpenActivityCenter = () => activity.OpenCommand.Execute(null);

        // 1.11.0: optional snapshot (saves + live lua) before a Fix installs or a Depots preset is applied.
        var snapshot = _host.Services.GetRequiredService<Services.Backups.ChangeSnapshot>();
        builds.TakeSnapshot = snapshot.TakeAsync;
        _host.Services.GetRequiredService<ModeViewModel>().EngineTools = _host.Services.GetRequiredService<EngineToolsViewModel>();
        builds.ReadVaultLua = _host.Services.GetRequiredService<Services.Backups.ManifestBackupService>().ReadBackupLua;
        _host.Services.GetRequiredService<FixesViewModel>().TakeSnapshot = snapshot.TakeAsync;
        manage.OpenSaveBackup = (appId, name) => Dispatcher.Invoke(() =>
        {
            var dialog = new SaveBackupDialog(
                _host.Services.GetRequiredService<SaveBackupViewModel>(), appId, name)
            { Owner = window };
            dialog.ShowDialog();
            _ = manage.RefreshSaveLocationsAsync(); // a folder may have been added in there
            if (manage.SelectedTile?.AppId == appId)
                manage.LastSaveBackupText = ManageViewModel.DescribeLastSaveBackup(saveBackups.LastBackupUtc(appId));
        });
        // Manage "Import save (.zip)…" → no dialog: pick a file, confirm, restore, toast.
        manage.OpenSaveImport = (appId, name) => Dispatcher.Invoke(() =>
        {
            var vm = _host.Services.GetRequiredService<SaveBackupViewModel>();
            vm.Load(appId, name);
            _ = vm.ImportCommand.ExecuteAsync(null);
        });
        manage.ExportLocalPackage = appId =>
            _host.Services.GetRequiredService<Services.Backups.ManifestBackupService>().ExportLocalPackageAsync(appId);

        // Steam regenerates appinfo.vdf from PICS, wiping launch edits. Check once at startup and
        // OFFER to re-apply — never silently, since applying closes Steam.
        _ = CheckLaunchOptionDriftAsync();

        // Home "recently added" + Add install banner "Reveal" → go to Manage and open that game's detail.
        Action<long> openInManage = appId =>
            Dispatcher.Invoke(() => { window.NavigateToManage(); _ = manage.OpenDetailForAppIdAsync(appId); });
        var home = _host.Services.GetRequiredService<HomeViewModel>();
        home.NavigateToGame = openInManage;
        download.NavigateToGame = openInManage;
        builds.NavigateToManage = openInManage; // Builds "Manage" button — the reverse of "Manage Build"

        // 1.11.0 Ctrl+P palette: pages, quick actions and installed games (local data only).
        WireCommandPalette(main, window, settingsVm, manage, builds, openInManage);

        cleanup.GameCleaned += (_, result) => Dispatcher.InvokeAsync(async () =>
        {
            if (!manage.IsRemoving && (result.LuaDeleted || result.GameFilesDeleted || result.AcfDeleted))
                await manage.LoadAsync();
            if (!builds.IsRemoving && result.LuaDeleted)
                await builds.LoadAsync();
            await home.RefreshLibraryAsync();
        });

        // Dragging a SteamDB / Steam store link onto either drop box installs that appid. Routed through
        // HandleProtocolUrl rather than calling ProtocolInstall directly, so a dropped link and
        // luatools://install/<id> are literally the same path and can't drift apart later.
        // DropInstallViewModel is transient, so Home and Add each hold their own instance.
        Func<long, Task> installByAppId = appId =>
        {
            Dispatcher.Invoke(() => HandleProtocolUrl($"luatools://install/{appId}"));
            return Task.CompletedTask;
        };
        home.Drop.InstallByAppId = installByAppId;
        download.Drop.InstallByAppId = installByAppId;

        // Home dashboard cells & shortcuts → section navigation.
        var extensionsVm = _host.Services.GetRequiredService<ExtensionsViewModel>();
        home.NavigateToAdd = () => Dispatcher.Invoke(window.NavigateToAdd);
        home.NavigateToDownloads = () => Dispatcher.Invoke(window.NavigateToDownloads);
        home.NavigateToPlugin = () => Dispatcher.Invoke(() =>
        {
            extensionsVm.SelectedTab = ExtensionsTab.Plugin;
            window.NavigateToExtensions();
        });
        home.NavigateToManage = () => Dispatcher.Invoke(window.NavigateToManage);
        home.NavigateToSettings = category => Dispatcher.Invoke(() =>
        {
            if (category is { } tab) settingsVm.SelectedCategory = tab;
            window.NavigateToSettings();
        });
        home.NavigateToMode = () => Dispatcher.Invoke(() =>
        {
            extensionsVm.SelectedTab = ExtensionsTab.Mode;
            window.NavigateToExtensions();
        });
        home.NavigateToAbout = () => Dispatcher.Invoke(window.NavigateToAbout);

        var healthScanVm = _host.Services.GetRequiredService<HealthScanViewModel>();
        healthScanVm.NavigateToMaintenance = () => Dispatcher.Invoke(() =>
        {
            settingsVm.SelectedCategory = SettingsCategory.BackupMaintenance;
            window.NavigateToSettings();
        });
        healthScanVm.NavigateToReinstallEngine = () => Dispatcher.Invoke(() =>
        {
            extensionsVm.SelectedTab = ExtensionsTab.Mode;
            window.NavigateToExtensions();
        });

        // Onboarding finished applying its actions → refresh the Home dashboard tiles (mode + plugin status).
        main.Onboarding.RefreshHome = () => Dispatcher.Invoke(() => home.LoadAsync());

        // Any game added (plugin store-page button, drag-drop, Add page, Fixes) → refresh the library views
        // live. LuaInstaller.Installed can fire on a background thread (plugin install), so marshal to UI.
        var luaInstaller = _host.Services.GetRequiredService<LuaInstaller>();
        var appInfo = _host.Services.GetRequiredService<SteamAppInfoCache>();

        // Manifest backup (off by default): after any install, back that game up on a pool thread. It waits for
        // the install to finish and never touches the installed game, so a failed backup cannot undo it.
        luaInstaller.Installed += _host.Services.GetRequiredService<Services.Backups.ManifestBackupService>().OnInstalled;

        luaInstaller.Installed += appId => Dispatcher.InvokeAsync(async () =>
        {
            _ = manage.LoadAsync();            // re-scan so Manage updates too if it's the visible page
            _ = builds.LoadAsync();            // a newly installed lua is a new variant in the vault
            await home.RefreshLibraryAsync();  // game appears (its cover may lag for newer titles)

            // Newer titles have no guessable header URL — the classic CDN path 404s and the real header is
            // a content-hashed store_item_assets URL that only comes from appdetails. Warm that game's
            // details at interactive priority (retries past throttling), then refresh again so its cover
            // fills in instead of staying blank until an app restart.
            if (await appInfo.EnsureFullDetailsAsync(appId))
                await home.RefreshLibraryAsync();
        });

        WireRemovedRefresh(luaInstaller, manage, home, Dispatcher);

        // Handle a protocol URL from the command line (first launch) or from a temp file left by a
        // second instance that exited before the signal listener was wired up.
        string? url = Program.StartupUrl ?? ProtocolService.TryReadPending();

        // A silent install launch (luatools://install/silent/<id>) runs headless: stay in the tray and
        // never surface the window. The window's Loaded handler (which restores auth) won't fire when we
        // skip Show(), so restore the session explicitly before the install runs.
        bool silentStartup = (url is not null && ProtocolService.Parse(url).Silent) || Program.StartMinimized;

        // Auto-exit after a silent install only when this was a COLD launch for it (StartupUrl came on the
        // command line, not from an already-running second instance) AND the user doesn't keep a tray app
        // around. Otherwise the app was already living somewhere and must stay.
        //
        // WantsResidentTrayApp, not MinimizeToTray: close-to-tray now defaults ON, so the effective setting
        // reads true for everyone and this condition would never fire again — every silent install a web
        // page triggered would leave a process and a tray icon the user never asked to start. The explicit
        // form asks the narrower question this actually needs: did the user CHOOSE to keep the app around.
        _exitAfterSilentInstall = silentStartup
            && Program.StartupUrl is not null
            && !_host.Services.GetRequiredService<SettingsService>().WantsResidentTrayApp;

        // Stays completed on a silent start, which runs no Steam flow.
        Task startupSteamFlow = Task.CompletedTask;
        if (silentStartup)
        {
            window.StartSilent();
            try { await main.InitializeAsync(); } catch (Exception ex) { AppLog.Log($"startup: main.InitializeAsync failed (continuing as guest): {ex.GetType().Name}: {ex.Message}"); /* offline → install proceeds as guest */ }
        }
        else
        {
            window.Show();

            // Stop Steam, run setup if there is any, then offer Steam back. Deliberately NOT awaited: the
            // stop has a ten-second grace period, and blocking startup on it would delay the protocol
            // handler and the update flow below behind a window the user can already see and click.
            startupSteamFlow = RunStartupSteamFlowAsync(window, main);

            // Background 100% offline local health scan (runs once the Steam flow settles).
            _ = RunStartupHealthScanAsync(window, main, healthScanVm, startupSteamFlow);
        }

        // Manifest backup catch-up. A one-shot silent install exits right after, so it skips this.
        if (!_exitAfterSilentInstall)
            _ = RunStartupManifestBackupAsync(main, startupSteamFlow, windowShown: !silentStartup);

        if (url is not null)
            HandleProtocolUrl(url);

        // Background, non-blocking Steam-open update flow (app + plugin), but ONLY in the loader context
        // (--tray-locked). A manual / protocol / silent-install launch skips it, so the app never
        // auto-updates or restarts mid-manual-use — it only happens when Steam launches us. (Velopack only
        // updates to a STRICTLY HIGHER version, so every release must bump --packVersion.)
        if (Program.SessionTrayLock)
            _ = RunUpdateFlowAsync();

        // NOTE: startup used to fire two outbound calls here — a Steam decryption-key upload (DonateKeys,
        // on by default, over plain HTTP) and an Umami telemetry ping (no opt-out). Both were removed;
        // see the note in AppConfig. Nothing was put in their place.

        // Warm the hardware-appid blacklist (refreshes from GitHub if the cache is stale). Fire-and-forget.
        _ = _host.Services.GetRequiredService<HardwareAppIdService>().EnsureFreshAsync();

        // AmethystTool update dot on Extensions without opening the page. See WarmAmethystToolStatusAsync.
        _ = WarmAmethystToolStatusAsync();

        // Rescue manifests this app used to write into config\depotcache, which Steam never reads. Silent,
        // idempotent, and costs nothing once the folder is gone. See DepotCacheMigrationService.
        _ = _host.Services.GetRequiredService<DepotCacheMigrationService>().RunAsync();
    }

    /// <summary>True once the app is quitting on its own or Windows is ending the session: a window closing then
    /// is not the user's close button.</summary>
    internal bool IsQuitting { get; private set; }

    private void Quit(int exitCode = 0)
    {
        IsQuitting = true;
        Shutdown(exitCode);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsQuitting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // No more relaunch signals once we are going down: their callbacks use the dispatcher and the host.
        foreach (var wait in _signalWaits) wait.Unregister(null);
        _signalWaits.Clear();

        // Was `async void`: WPF continued tearing the process down at the first await, so _host.StopAsync()
        // frequently never finished — hosted services (the HTTP listener, the CEF injector) were killed
        // mid-shutdown rather than stopped, and _host.Dispose() could be skipped entirely. Block here
        // instead, with a bound so a wedged service can't hang the exit.
        try
        {
            // If an update was downloaded but not yet applied, stage it for after exit.
            if (Updates.HasStagedUpdate)
                Updates.ApplyOnExit();
        }
        catch (Exception ex) { LogCrash("OnExit/ApplyOnExit", ex); }

        try
        {
            // Deliberate sync-over-async, and the one place it is correct here. OnExit cannot be awaited by
            // WPF, and making it `async void` (what it was) means the framework carries on tearing the
            // process down at the first await — so StopAsync often never finished and Dispose was skipped.
            // CAUTION: OnExit runs on the UI thread, inside a dispatcher callback, with the dispatcher still
            // alive — a hosted service that posts to it while this blocks deadlocks the exit (DownloadQueue
            // did, leaving the process alive after tray "Exit"). The 5s token only reaches services that
            // honour it, so the wait itself is bounded too.
            if (!_host.StopAsync(TimeSpan.FromSeconds(5)).Wait(TimeSpan.FromSeconds(6)))
                AppLog.Log("shutdown: host did not stop within 6s; exiting anyway");
        }
        catch (Exception ex) { LogCrash("OnExit/StopAsync", ex); }

        try { _host.Dispose(); } catch (Exception ex) { LogCrash("OnExit/Dispose", ex); }

        base.OnExit(e);
    }

    internal const string RelaunchExeVariable = "LUATOOLS_RELAUNCH_EXE";

    /// <summary>
    /// The delayed-start command. The exe path travels in an environment variable rather than inside the
    /// command line: cmd expands <c>%…%</c> in the command text even within quotes, so an install path such as
    /// <c>C:\100%tools\</c> was mangled, while a variable's VALUE is inserted verbatim.
    /// </summary>
    internal static System.Diagnostics.ProcessStartInfo RelaunchStartInfo(string exe)
    {
        // Full path: a bare "cmd.exe" is looked up in the app folder first. System32 as the working directory
        // also keeps "timeout" resolving there and leaves the install folder unlocked.
        var psi = new System.Diagnostics.ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/c timeout /t 2 /nobreak >nul & start \"\" \"%{RelaunchExeVariable}%\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
        };
        psi.Environment[RelaunchExeVariable] = exe;
        return psi;
    }

    /// <summary>Relaunch the app (used after a language change). The single-instance mutex is released
    /// only when THIS process exits, so we start the new instance via a short delayed shell command — by
    /// the time it launches the exe, our mutex is free and the new instance won't bow out.</summary>
    private void RelaunchApp()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe is not null)
            {
                // cmd: wait ~1.2s for this process's mutex to release, then start the exe detached.
                System.Diagnostics.Process.Start(RelaunchStartInfo(exe));
            }
        }
        catch { /* if relaunch fails, the user can reopen manually */ }
        finally
        {
            Quit();
        }
    }

    /// <summary>Subscribes Home and Manage to live refreshes whenever a game's lua is removed outside those pages.</summary>
    internal static Action<long> WireRemovedRefresh(
        LuaInstaller installer,
        ManageViewModel manage,
        HomeViewModel home,
        System.Windows.Threading.Dispatcher dispatcher)
    {
        Action<long> handler = removedAppId => _ = dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (manage.SelectedTile?.AppId == removedAppId && !manage.IsRemoving)
                    manage.SelectedTile = null;
                await Task.WhenAll(manage.LoadAsync(), home.RefreshLibraryAsync());
            }
            catch (Exception ex)
            {
                AppLog.Log($"remove: UI refresh failed: {ex.GetType().Name}: {ex.Message}");
            }
        });
        installer.Removed += handler;
        return handler;
    }

    /// <summary>Route a luatools:// protocol URL to the appropriate page and action.</summary>
    private void HandleProtocolUrl(string url)
    {
        var (action, appId, silent) = ProtocolService.Parse(url);
        if (action is null || appId is null) return;

        var window = _host.Services.GetRequiredService<MainWindow>();
        var download = _host.Services.GetRequiredService<DownloadViewModel>();
        var manage = _host.Services.GetRequiredService<ManageViewModel>();
        var fixes = _host.Services.GetRequiredService<FixesViewModel>();

        switch (action)
        {
            case "game":
                window.NavigateToAdd();
                download.SeedSearch(appId.Value);
                break;
            case "install":
                if (silent)
                {
                    // The luatools:// handler is registered machine-wide under HKCU, so ANY web page can
                    // navigate to luatools://install/silent/<appid>. The silent variant then wrote a lua
                    // into Steam's stplug-in with no window, no prompt and no way for the user to know it
                    // had happened until the balloon fired. Confirm once before doing it — a genuine
                    // install button on the site is one extra click; a drive-by is stopped.
                    if (MessageBox.Show(
                            string.Format(LuaToolsGui.Resources.Strings.Protocol_SilentInstall_Body, appId.Value),
                            LuaToolsGui.Resources.Strings.Protocol_SilentInstall_Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        // Declined. A cold launch existed only to run this install — don't leave a ghost
                        // process (or tray icon) behind.
                        if (_exitAfterSilentInstall) Quit();
                        break;
                    }

                    // Headless: don't navigate or surface; install in the background, then a tray balloon.
                    _ = download.ProtocolInstall(appId.Value,
                        (msg, error) => Dispatcher.Invoke(() =>
                        {
                            window.ShowInstallNotification(msg, error);
                            // Cold launch + no tray app wanted → exit once the balloon has had time to show.
                            if (_exitAfterSilentInstall)
                                _ = Task.Delay(6000).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
                        }));
                }
                else
                {
                    window.NavigateToAdd();
                    _ = download.ProtocolInstall(appId.Value);
                }
                break;
            case "manage":
                window.NavigateToManage();
                _ = manage.OpenDetailForAppIdAsync(appId.Value);
                break;
            case "fix":
                window.NavigateToFixes();
                _ = fixes.OpenForAppIdAsync(appId.Value);
                break;
        }
    }
}
