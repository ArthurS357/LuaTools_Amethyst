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
    [NotifyPropertyChangedFor(nameof(IsRealUser))]
    [NotifyPropertyChangedFor(nameof(FooterStatus))]
    private bool _isGuest = true;

    public bool IsRealUser => !IsGuest;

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

    public MainViewModel(AuthService auth, SteamService steam, OnboardingViewModel onboarding, SettingsService? settings = null)
    {
        _auth = auth;
        _steam = steam;
        _settings = settings;
        _isSidebarCollapsed = settings?.SidebarCollapsed ?? false;
        Onboarding = onboarding;
        _auth.AuthStateChanged += () => IsGuest = _auth.IsGuest;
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

    /// <summary>Shown under a failed sign-in (timeout, provider down): the Discord /login code path.</summary>
    [RelayCommand]
    private void UseManualCode() => _auth.OpenManualCode?.Invoke();

    /// <summary>Confirm, then kill + relaunch Steam so newly added/removed luas take effect.</summary>
    [RelayCommand]
    private void RestartSteam()
    {
        var result = MessageBox.Show(
            Resources.Strings.Main_RestartSteam_Ask,
            Resources.Strings.Manage_RestartSteam_Title,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;

        if (!_steam.RestartSteam())
            MessageBox.Show(
                Resources.Strings.Manage_RestartSteam_Failed,
                Resources.Strings.Manage_RestartSteam_Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
    }
}
