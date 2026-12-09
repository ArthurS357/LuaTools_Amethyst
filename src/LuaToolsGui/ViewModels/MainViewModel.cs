using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly SteamService _steam;
    private readonly SettingsService? _settings;

    /// <summary>The first-run welcome overlay VM (hosted at the window root, shown via its IsOpen).</summary>
    public OnboardingViewModel Onboarding { get; }

    /// <summary>App version shown in the nav pane footer, e.g. "v1.0.1". Read from the assembly.</summary>
    public string VersionLabel { get; } = $"v{AppVersion.Current}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterStatus))]
    private bool _isGuest = true;

    /// <summary>Bottom-of-pane line: version plus auth state. No username shown (privacy).</summary>
    public string FooterStatus =>
        $"{VersionLabel} · {(IsGuest ? Resources.Strings.Nav_Footer_Guest : Resources.Strings.Nav_Footer_LoggedIn)}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarExpanded))]
    [NotifyPropertyChangedFor(nameof(SidebarToggleLabel))]
    private bool _isSidebarCollapsed;

    // Read-only on purpose: only ToggleSidebar may change (and persist) the state, never the pane itself.
    public bool IsSidebarExpanded => !IsSidebarCollapsed;

    public string SidebarToggleLabel =>
        IsSidebarCollapsed ? Resources.Strings.Nav_Sidebar_Expand : Resources.Strings.Nav_Sidebar_Collapse;

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        if (_settings is not null)
            _settings.SidebarCollapsed = value;
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    /// <summary>
    /// Window/taskbar title. The product name now carries the distinction on its own — the temporary
    /// "privacy fork" tag next to the version is gone, since "LuaTools Amethyst" is already unambiguous.
    /// The About page states what the fork changes.
    /// </summary>
    public string WindowTitle { get; } = Resources.Strings.App_DisplayName;

    [ObservableProperty] private bool _isSigningIn;
    [ObservableProperty] private string? _signInError;

    /// <summary>Owner of the unified Games tabs (Add, Downloads, Manage) and active downloads badge.</summary>
    public GamesHubViewModel Games { get; }

    /// <summary>Owner of the Mode/Plugin update dots; the Extensions sidebar dot reads it.</summary>
    public ExtensionsViewModel Extensions { get; }

    /// <summary>Local AmethystTool × Steam health scanner state and completion pop-up VM.</summary>
    public HealthScanViewModel HealthScan { get; }

    /// <summary>Activity Center overlay (title bar button, Settings, Ctrl+P): log timeline and diagnostic export.</summary>
    public ActivityCenterViewModel Activity { get; }

    /// <summary>Ctrl+P command palette (pages, quick actions, installed games). Entries are supplied by the app.</summary>
    public CommandPaletteViewModel Palette { get; } = new();

    /// <summary>
    /// A newer build of THIS app is downloaded and waiting (About dot). Set by
    /// <see cref="UpdateService.UpdateReady"/>, so it only ever shows what an existing check found: the
    /// Steam-open flow, About's "Check for updates", or /check-updates. Self-update off (no
    /// <c>AppUpdateRepos</c>) means no check, so the dot can never appear. Cleared by the restart that applies it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AboutNavLabel))]
    private bool _hasAppUpdate;

    public string AboutNavLabel => ExtensionsViewModel.WithUpdate(Resources.Strings.About_Nav, HasAppUpdate);

    public string ExtensionsNavLabel =>
        ExtensionsViewModel.WithUpdate(Resources.Strings.Nav_Extensions, Extensions.HasAnyUpdate);

    public MainViewModel(AuthService auth, SteamService steam, OnboardingViewModel onboarding,
        SettingsService? settings = null, ExtensionsViewModel? extensions = null, UpdateService? updates = null,
        HealthScanViewModel? healthScan = null, GamesHubViewModel? games = null, ActivityCenterViewModel? activity = null)
    {
        _auth = auth;
        _steam = steam;
        _settings = settings;
        _isSidebarCollapsed = settings?.SidebarCollapsed ?? false;
        Onboarding = onboarding;
        HealthScan = healthScan ?? new HealthScanViewModel();
        Games = games ?? new GamesHubViewModel();
        Activity = activity ?? new ActivityCenterViewModel();
        _auth.AuthStateChanged += () => IsGuest = _auth.IsGuest;

        Extensions = extensions ?? new ExtensionsViewModel();
        Extensions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExtensionsViewModel.HasAnyUpdate))
                OnPropertyChanged(nameof(ExtensionsNavLabel));
        };

        // Raised only once an update is downloaded and staged (an integrity refusal never raises it). This VM is
        // built before any check runs, so there is nothing staged to read up front.
        if (updates is not null)
            updates.UpdateReady += () => ExtensionsViewModel.OnUi(() => HasAppUpdate = true);
    }

    public async Task InitializeAsync()
    {
        await _auth.InitializeAsync();
        IsGuest = _auth.IsGuest;
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        SignInError = null;
        try
        {
            await _auth.SignInAsync();
        }
        catch (Exception ex)
        {
            SignInError = ex.Message;
        }
        finally
        {
            IsSigningIn = false;
        }
    }

    [ObservableProperty] private bool _isKeyboardShortcutsOpen;

    /// <summary>Shell gate so opening the shortcuts modal via click or F1 respects active modals/flyouts.</summary>
    internal Func<bool>? CanOpenKeyboardShortcuts { get; set; }

    [RelayCommand]
    private void OpenKeyboardShortcuts()
    {
        if (!IsKeyboardShortcutsOpen && (CanOpenKeyboardShortcuts?.Invoke() ?? true))
            IsKeyboardShortcutsOpen = true;
    }

    [RelayCommand]
    private void CloseKeyboardShortcuts() => IsKeyboardShortcutsOpen = false;

    [RelayCommand]
    private void ToggleKeyboardShortcuts()
    {
        if (IsKeyboardShortcutsOpen)
            CloseKeyboardShortcuts();
        else
            OpenKeyboardShortcuts();
    }

    /// <summary>Shown under a failed sign-in (timeout, provider down): the Discord /login code path.</summary>
    [RelayCommand]
    private void UseManualCode() => _auth.OpenManualCode?.Invoke();

    /// <summary>Confirm, then kill + relaunch Steam so newly added/removed luas take effect.</summary>
    [RelayCommand]
    private async Task RestartSteam()
    {
        var result = MessageBox.Show(
            Resources.Strings.Main_RestartSteam_Ask,
            Resources.Strings.Manage_RestartSteam_Title,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;

        if (await _steam.RestartSteamAsync() == false)
            MessageBox.Show(
                Resources.Strings.Manage_RestartSteam_Failed,
                Resources.Strings.Manage_RestartSteam_Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
    }
}
