using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;

namespace LuaToolsGui;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow, ITrayWindow
{
    private readonly SettingsService _settings;
    private readonly TrayService _tray;
    private readonly IServiceProvider _services;
    private IInputElement? _shortcutsReturnFocus;
    private IInputElement? _healthReturnFocus;
    private IInputElement? _activityReturnFocus;
    private IInputElement? _paletteReturnFocus;

    public MainWindow(MainViewModel viewModel, IServiceProvider services, SettingsService settings,
        SteamService steam)
    {
        _settings = settings;
        InitializeComponent();
        DataContext = viewModel;

        // NavigationView resolves page instances (DownloadView/SettingsView) from DI.
        RootNavigation.SetServiceProvider(services);

        // The tray icon and the close-versus-quit rule live in TrayService; this window is only the
        // ITrayWindow it drives. Everything the rule depends on is read at each close, not captured here —
        // the setting is a toggle the user can flip while the app runs, and Program.SessionTrayLock is set
        // by a signal from a --tray-locked relaunch after this constructor has long returned.
        _tray = new TrayService(
            new NotifyIconTray(
                LuaToolsGui.Resources.Strings.App_DisplayName,
                LuaToolsGui.Resources.Strings.Tray_Open,
                LuaToolsGui.Resources.Strings.Tray_Exit),
            this,
            closeToTrayEnabled: () => TrayService.KeepsInTray(_settings.CloseChoice, Program.SessionTrayLock),
            // Loader-launched session, or a Steam this session started: the tray "Exit" closes Steam first,
            // then the app. Graceful (-shutdown) only, never a kill — Kill(entireProcessTree) on a Steam that
            // launched this process would take this process down mid-exit, and a forced kill costs Steam its
            // clean shutdown. Evaluated at Exit, not here: the launched PID changes at runtime.
            beforeTrayExit: () =>
                TrayService.SteamExitReason(Program.LaunchedTrayLocked, SteamService.SteamRunningIsTheOneWeLaunched())
                    is { } why
                    ? StopSteamBeforeExit("tray exit", why)
                    : Task.CompletedTask,
            // The X with "Close LuaTools and Steam": the same graceful stop, whoever started Steam.
            steamStopForClose: () =>
                TrayService.ClosesSteam(_settings.CloseChoice, Application.Current is App { IsQuitting: true },
                    SteamService.IsSteamRunning)
                    ? () => StopSteamBeforeExit("window close", "chosen in Settings")
                    : null);

        Task StopSteamBeforeExit(string from, string why) => Task.Run(() =>
        {
            AppLog.Log($"{from}: closing Steam ({why})");
            AppLog.Log($"{from}: Steam {steam.StopSteamGraceful(allowKill: false, grace: TimeSpan.FromSeconds(3))}");
        });

        Closing += OnWindowClosing;

        _services = services;
        RootNavigation.Navigated += (_, e) => CurrentPage = e.Page as DependencyObject;
        viewModel.CanOpenKeyboardShortcuts = () => !HasBlockingModalOtherThanShortcuts(viewModel);
        viewModel.Activity.CanOpen = () => !ShortcutsBlocked(viewModel);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.HealthScan.PropertyChanged += OnHealthScanPropertyChanged;
        viewModel.Activity.PropertyChanged += OnActivityPropertyChanged;
        viewModel.Palette.PropertyChanged += OnPalettePropertyChanged;
        viewModel.HealthScan.ScanStarting += OnHealthScanStarting;
        // A static event: without the removal in Closed it would keep this window alive for the process.
        System.ComponentModel.PropertyChangedEventHandler onSystemParameters = (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Dispatcher.BeginInvoke(() => ApplyGlass(_settings.EnableGlassmorphism));
        };
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= onSystemParameters;
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.HealthScan.PropertyChanged -= OnHealthScanPropertyChanged;
            viewModel.Activity.PropertyChanged -= OnActivityPropertyChanged;
            viewModel.Palette.PropertyChanged -= OnPalettePropertyChanged;
            viewModel.HealthScan.ScanStarting -= OnHealthScanStarting;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (HandlePreviewKeyDown(e.Key, Keyboard.Modifiers, e.IsRepeat)) e.Handled = true;
        };

        // Before the window has a handle: WPF-UI applies the backdrop in OnSourceInitialized, so the first
        // frame is already the right one. Re-run when Windows toggles high contrast, which turns glass off.
        ApplyGlass(_settings.EnableGlassmorphism);
        SystemParameters.StaticPropertyChanged += onSystemParameters;

        Loaded += async (_, _) =>
        {
            RootNavigation.Navigate(typeof(HomeView));
            try { await viewModel.InitializeAsync(); }
            catch (Exception ex) { AppLog.Log($"MainWindow: InitializeAsync failed (continuing as guest): {ex.GetType().Name}: {ex.Message}"); /* auth restore failed (e.g. offline) — UI still loads as guest */ }
        };
    }

    // ── Glass effect ────────────────────────────────────────────────

    /// <summary>
    /// Show or drop the glass effect, live (Settings → General). <see cref="GlassPolicy"/> decides; this only
    /// applies the decision. Setting <see cref="Wpf.Ui.Controls.FluentWindow.WindowBackdropType"/> at runtime
    /// goes through WPF-UI's own change handler, which applies or removes the DWM backdrop on the live handle.
    ///
    /// <para>
    /// Backgrounds are attached with <see cref="FrameworkElement.SetResourceReference"/> (the code form of
    /// {DynamicResource}), never by assigning a brush object: the brushes stay the shared, unfrozen ones the
    /// accent switch repaints in place. Turning glass OFF also puts the Window's own Background back, because
    /// WPF-UI's RemoveBackdrop replaces it with its fallback grey, which shows on resize before the grid paints.
    /// </para>
    ///
    /// <para>
    /// Runs only at construction, on the Settings toggle and when Windows toggles high contrast — never on
    /// navigation — and WPF-UI ignores a set to the value it already has, so the DWM backdrop is set once.
    /// The Windows 11 gate is <c>IsSupported(Mica)</c> on purpose: WPF-UI reports Acrylic as supported back
    /// to Windows 7. On the original Windows 11 release (21H2, before DWMSBT) WPF-UI falls back to its legacy
    /// Mica attribute for any backdrop, which is darker than Acrylic, so the contrast guarantee still holds.
    /// </para>
    /// </summary>
    public void ApplyGlass(bool enabled)
    {
        bool active = GlassPolicy.IsActive(
            enabled,
            Wpf.Ui.Controls.WindowBackdrop.IsSupported(Wpf.Ui.Controls.WindowBackdropType.Mica),
            SystemParameters.HighContrast);

        WindowBackdropType = active ? Wpf.Ui.Controls.WindowBackdropType.Acrylic : Wpf.Ui.Controls.WindowBackdropType.None;
        ShellRoot.SetResourceReference(Panel.BackgroundProperty, GlassPolicy.ShellBrushKey(active));
        if (!active) SetResourceReference(BackgroundProperty, GlassPolicy.SolidShellBrushKey);

        if (enabled && !active)
            AppLog.Log("glass: requested but not shown (Acrylic needs Windows 11 and no high contrast); solid window");
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsKeyboardShortcutsOpen) || DataContext is not MainViewModel vm)
            return;

        if (vm.IsKeyboardShortcutsOpen)
        {
            _shortcutsReturnFocus ??= Keyboard.FocusedElement ?? ShortcutsHelpButton;
            Motion.AnimateEntrance(ShortcutsOverlay.Dialog, fromY: 12, duration: Motion.ViewTransitionDuration);
            Dispatcher.BeginInvoke(() => ShortcutsOverlay.CloseShortcutsButton.Focus(), DispatcherPriority.Input);
            return;
        }

        IInputElement? returnTarget = _shortcutsReturnFocus;
        _shortcutsReturnFocus = null;
        if (returnTarget is UIElement { IsVisible: true, Focusable: true, IsEnabled: true } target)
            target.Focus();
        else if (ShortcutsHelpButton.IsVisible)
            ShortcutsHelpButton.Focus();
    }

    private void OnHealthScanStarting(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.HealthScan.IsOverlayOpen)
            _healthReturnFocus ??= Keyboard.FocusedElement;
    }

    private void OnHealthScanPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        if (e.PropertyName == nameof(HealthScanViewModel.IsScanning)
            && !vm.HealthScan.IsScanning
            && !vm.HealthScan.IsOverlayOpen)
        {
            _healthReturnFocus = null;
            return;
        }

        if (e.PropertyName != nameof(HealthScanViewModel.IsOverlayOpen))
            return;

        if (vm.HealthScan.IsOverlayOpen)
        {
            _healthReturnFocus ??= Keyboard.FocusedElement ?? RootNavigation;
            Motion.AnimateEntrance(HealthOverlay.Dialog, fromY: 12, duration: Motion.ViewTransitionDuration);
            Dispatcher.BeginInvoke(() => HealthOverlay.CloseHealthOverlayButton.Focus(), DispatcherPriority.Input);
            return;
        }

        IInputElement? returnTarget = _healthReturnFocus;
        _healthReturnFocus = null;
        if (returnTarget is UIElement { IsVisible: true, Focusable: true, IsEnabled: true } target)
            target.Focus();
        else if (RootNavigation.IsVisible)
            RootNavigation.Focus();
    }

    private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ActivityCenterViewModel.IsOpen) || DataContext is not MainViewModel vm)
            return;

        if (vm.Activity.IsOpen)
        {
            _activityReturnFocus ??= Keyboard.FocusedElement ?? ActivityCenterButton;
            Motion.AnimateEntrance(ActivityOverlay.Dialog, fromY: 12, duration: Motion.ViewTransitionDuration);
            Dispatcher.BeginInvoke(() => ActivityOverlay.CloseActivityButton.Focus(), DispatcherPriority.Input);
            return;
        }

        IInputElement? returnTarget = _activityReturnFocus;
        _activityReturnFocus = null;
        if (returnTarget is UIElement { IsVisible: true, Focusable: true, IsEnabled: true } target)
            target.Focus();
        else if (ActivityCenterButton.IsVisible)
            ActivityCenterButton.Focus();
    }

    private void OnPalettePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CommandPaletteViewModel.IsOpen) || DataContext is not MainViewModel vm)
            return;

        if (vm.Palette.IsOpen)
        {
            _paletteReturnFocus ??= Keyboard.FocusedElement;
            Motion.AnimateEntrance(PaletteOverlay.Dialog, fromY: -8, duration: Motion.ViewTransitionDuration);
            Dispatcher.BeginInvoke(() => PaletteOverlay.PaletteSearchBox.Focus(), DispatcherPriority.Input);
            return;
        }

        // A row may have navigated or opened another modal: only restore focus to something still on screen.
        IInputElement? returnTarget = _paletteReturnFocus;
        _paletteReturnFocus = null;
        if (returnTarget is UIElement { IsVisible: true, Focusable: true, IsEnabled: true } target)
            target.Focus();
    }

    // ── Keyboard shortcuts ──────────────────────────────────────────

    // A held key repeats: one action per press, not a flicker that rewrites settings.json or bounces tabs.
    internal bool HandlePreviewKeyDown(Key key, ModifierKeys modifiers, bool isRepeat) =>
        !isRepeat && HandleShellShortcut(key, modifiers);

    /// <summary>
    /// F1 toggles the keyboard shortcuts reference modal (Esc closes it);
    /// F5 / Ctrl+R refreshes the active tab when its Refresh command can execute;
    /// Ctrl+B toggles the sidebar; Ctrl+K focuses the current page's search (or jumps to Add);
    /// Ctrl+1..Ctrl+6 (top row or NumPad) navigate to the 6 primary sidebar pages in menu order;
    /// Ctrl+, opens Settings. Requires exact modifier matching, leaving Ctrl+C/V/A
    /// and all editing keys untouched. Returns true only when the shortcut actually ran — the caller marks
    /// the key handled on that and nothing else. Blocked while a modal is up: a dialog window, the first-run
    /// overlay, the keyboard shortcuts overlay, or a page confirmation overlay / detail flyout (see <see cref="HasOpenOverlay"/>).
    /// </summary>
    internal bool HandleShellShortcut(Key key, ModifierKeys modifiers)
    {
        if (DataContext is not MainViewModel vm) return false;

        if (modifiers == ModifierKeys.None)
        {
            // The palette is the top shell modal (only onboarding and dialog windows sit above it).
            if (key == Key.Escape && vm.Palette.IsOpen)
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || vm.Onboarding is { IsOpen: true })
                    return false;
                vm.Palette.CloseCommand.Execute(null);
                return true;
            }

            // HealthOverlay sits above ShortcutsOverlay in Z-order; a dialog window or onboarding above it keeps the key.
            if (key == Key.Escape && vm.HealthScan.IsOverlayOpen)
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || vm.Onboarding is { IsOpen: true })
                    return false;
                vm.HealthScan.CloseOverlayCommand.Execute(null);
                return true;
            }

            // The Activity Center sits between HealthOverlay and the shortcuts guide in Z-order.
            if (key == Key.Escape && vm.Activity.IsOpen)
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || vm.Onboarding is { IsOpen: true })
                    return false;
                vm.Activity.CloseCommand.Execute(null);
                return true;
            }

            // Esc / F1 close the shortcuts guide next (never behind HealthOverlay); modal/onboarding above it keeps the key.
            if ((key is Key.Escape or Key.F1) && vm.IsKeyboardShortcutsOpen)
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal
                    || vm.Onboarding is { IsOpen: true }
                    || vm.HealthScan.IsOverlayOpen
                    || vm.Activity.IsOpen
                    || vm.Palette.IsOpen)
                    return false;
                vm.CloseKeyboardShortcutsCommand.Execute(null);
                return true;
            }

            if (key == Key.F1)
            {
                if (ShortcutsBlocked(vm)) return false;
                vm.OpenKeyboardShortcutsCommand.Execute(null); // OnViewModelPropertyChanged records the focus to restore
                return true;
            }

            return key == Key.F5 && TryRefreshCurrentPage(vm);
        }

        if (modifiers != ModifierKeys.Control) return false;

        if (key == Key.R) return TryRefreshCurrentPage(vm);

        if (key == Key.P)
        {
            if (vm.Palette.IsOpen)
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || vm.Onboarding is { IsOpen: true })
                    return false;
                vm.Palette.CloseCommand.Execute(null);
                return true;
            }
            if (ShortcutsBlocked(vm)) return false;
            _ = vm.Palette.OpenAsync();
            return true;
        }

        Type? navTarget = PageForNavigationShortcut(key);
        if (key is not (Key.B or Key.K) && navTarget is null) return false;
        if (ShortcutsBlocked(vm)) return false;

        if (key == Key.B)
        {
            vm.ToggleSidebarCommand.Execute(null);
            return true;
        }

        if (navTarget is not null)
        {
            RootNavigation.Navigate(navTarget);
            return true;
        }

        if (CurrentPage is ISearchFocusable here)
        {
            here.FocusSearch();
            return true;
        }

        NavigateToAdd();
        (_services.GetService(typeof(GamesHubView)) as ISearchFocusable)?.FocusSearch();
        return true;
    }

    internal static Type? PageForNavigationShortcut(Key key) => key switch
    {
        Key.D1 or Key.NumPad1 => typeof(HomeView),
        Key.D2 or Key.NumPad2 => typeof(GamesHubView),
        Key.D3 or Key.NumPad3 => typeof(BuildsView),
        Key.D4 or Key.NumPad4 => typeof(FixesView),
        Key.D5 or Key.NumPad5 => typeof(ExtensionsView),
        Key.D6 or Key.NumPad6 => typeof(AboutView),
        Key.OemComma => typeof(SettingsView),
        _ => null,
    };

    /// <summary>The page the navigation view is showing (null before the first navigation). Tracked from
    /// Navigated: WPF-UI keeps its content presenter internal.</summary>
    private DependencyObject? CurrentPage { get; set; }

    internal bool HasAnyOpenInPageOverlay() =>
        HasOpenOverlay(CurrentPage, TryFindResource("ScrimBrush"), TryFindResource("ScrimSoftBrush"));

    private bool HasBlockingModalOtherThanShortcuts(MainViewModel vm) =>
        System.Windows.Interop.ComponentDispatcher.IsThreadModal
        || vm.Onboarding is { IsOpen: true }
        || vm.HealthScan.IsOverlayOpen
        || vm.Activity.IsOpen
        || vm.Palette.IsOpen
        || HasAnyOpenInPageOverlay();

    private bool ShortcutsBlocked(MainViewModel vm) =>
        vm.IsKeyboardShortcutsOpen || HasBlockingModalOtherThanShortcuts(vm);

    /// <summary>F5 / Ctrl+R: refresh the active page only when nothing modal is up and its command can run.</summary>
    private bool TryRefreshCurrentPage(MainViewModel vm) =>
        !ShortcutsBlocked(vm) && CurrentPage is IRefreshableView refreshable && refreshable.TryRefresh();

    /// <summary>
    /// True when a visible element under <paramref name="page"/> is painted with one of the
    /// <paramref name="scrims"/>. Every in-page modal is a full-cover scrim layer: ScrimBrush for the
    /// confirmations (ConfirmOverlay, AddOverwriteOverlay, the Mode page's Steam prompt, the Fixes revert prompt),
    /// ScrimSoftBrush for the Manage and Fixes detail flyouts. Nothing else uses either brush (the onboarding's
    /// ScrimLightBrush is checked on its own), so this reads "a modal is open" without the shell knowing any
    /// page's view model.
    /// </summary>
    internal static bool HasOpenOverlay(DependencyObject? page, params object?[] scrims)
    {
        if (page is null) return false;
        if (page is UIElement { IsVisible: false }) return false; // nothing under a hidden element is on screen
        object? background = page switch { Panel p => p.Background, Border b => b.Background, _ => null };
        if (background is not null && scrims.Any(s => ReferenceEquals(s, background))) return true;

        int count = VisualTreeHelper.GetChildrenCount(page);
        for (int i = 0; i < count; i++)
        {
            if (HasOpenOverlay(VisualTreeHelper.GetChild(page, i), scrims)) return true;
        }
        return false;
    }

    // ── System tray ─────────────────────────────────────────────────

    /// <summary>The window's close (X) button follows <see cref="SettingsService.CloseChoice"/>: hide to the tray
    /// (the default), quit, or close Steam and quit. A --tray-locked launch (the loader passes this to keep the
    /// backend alive — session-only) also hides on "quit". The rules are <see cref="TrayService.KeepsInTray"/>,
    /// <see cref="TrayService.ClosesSteam"/> and <see cref="TrayService.Decide"/>.</summary>
    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e) =>
        e.Cancel = _tray.HandleCloseRequest() is WindowCloseAction.HideToTray;

    /// <summary>Bring the window back from the tray (tray double-click, "Open" menu, or Minimize-to-tray
    /// being turned off in Settings).</summary>
    public void RestoreFromTray() => _tray.Restore();

    /// <summary>Launch tray-only for a headless install (luatools://install/silent/&lt;id&gt;): show the tray
    /// icon but never surface the window. The app sits in the background and reports via a balloon tip.</summary>
    public void StartSilent() => _tray.ShowIconOnly();

    /// <summary>Pop a Windows balloon from the tray icon — reports a silent install's outcome.</summary>
    public void ShowInstallNotification(string message, bool error) =>
        _tray.ShowBalloon(LuaToolsGui.Resources.Strings.App_DisplayName, message, error);

    // ── ITrayWindow ─────────────────────────────────────────────────

    void ITrayWindow.HideWindow() => Hide();

    void ITrayWindow.RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;

        // Activate() alone often loses to Windows' foreground rules when the request comes from another
        // process (a relaunch). Bouncing Topmost reliably pulls the window to the front.
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    void ITrayWindow.CloseWindow() => Close();

    // ShutdownMode is OnExplicitShutdown (a silent/--minimized launch never shows a window, so
    // OnLastWindowClose would otherwise tear the app down before it does anything) — so a real window
    // close has to ask for shutdown itself instead of relying on the window count.
    void ITrayWindow.Shutdown() => Application.Current.Shutdown();

    /// <summary>Switch to the unified Games hub on the requested tab.</summary>
    public void NavigateToGames(GamesTab tab)
    {
        if (DataContext is MainViewModel vm)
            vm.Games.SelectedTab = tab;
        RootNavigation.Navigate(typeof(GamesHubView));
    }

    /// <summary>Switch to the Add tab inside Games (used by the Manage page's "Update" action).</summary>
    public void NavigateToAdd() => NavigateToGames(GamesTab.Add);

    /// <summary>Switch to Manage inside Games (used by Home's "recently added" cards). Caller opens the detail.</summary>
    public void NavigateToManage() => NavigateToGames(GamesTab.Manage);

    /// <summary>Switch to Downloads inside Games (used by the Depots page's "sent to Downloads" notice).</summary>
    public void NavigateToDownloads() => NavigateToGames(GamesTab.Downloads);

    /// <summary>Switch to the offline vault inside Games (command palette).</summary>
    public void NavigateToVault() => NavigateToGames(GamesTab.Vault);

    /// <summary>Switch to Builds (used by the Manage flyout's "Manage Build"). Caller selects the game.</summary>
    public void NavigateToBuilds() => RootNavigation.Navigate(typeof(BuildsView));

    /// <summary>Switch to Settings (used when a guest hits a protected action).</summary>
    public void NavigateToSettings() => RootNavigation.Navigate(typeof(SettingsView));

    /// <summary>Switch to Fixes (used by the protocol handler to open a specific game's fixes).</summary>
    public void NavigateToFixes() => RootNavigation.Navigate(typeof(FixesView));

    /// <summary>Switch to Extensions (used by Home's Plugin Status tile and Active Backend row).</summary>
    public void NavigateToExtensions() => RootNavigation.Navigate(typeof(ExtensionsView));

    /// <summary>Switch to About (used by Home's privacy row). About owns
    /// the manual update check, so Home links to it instead of holding a second path to the updater.</summary>
    public void NavigateToAbout() => RootNavigation.Navigate(typeof(AboutView));

    // "Restart Steam" is an action, not a page — run the command, don't leave it selected.
    private void RestartSteam_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.RestartSteamCommand.Execute(null);
    }
}
