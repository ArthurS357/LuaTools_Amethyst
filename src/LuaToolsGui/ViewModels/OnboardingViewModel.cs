using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Models;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// First-run welcome overlay. Shown once (gated by <see cref="CacheService.OnboardingComplete"/>) over the
/// whole app: offers Discord sign-in, "apply recommended settings" (AmethystTool; FastFetch stays off) and
/// "install the plugin", then applies the chosen actions on "Let's go!" and dismisses.
///
/// <para>
/// Onboarding installs ONLY the Amethyst ecosystem (ArthurS357/BetterSteamTools-Amethyst and
/// ArthurS357/Front-end-Amethyst). Third-party backends such as madoiscool/BetterSteamTools are an explicit,
/// warned choice on the Mode page and are never fetched here.
/// </para>
/// </summary>
public partial class OnboardingViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly CacheService _cache;
    private readonly SettingsService _settings;
    private readonly AmethystToolService _amethyst;
    private readonly SteamService _steam;
    private readonly PluginInstallerService _installer;
    private readonly ToastService _toast;

    public OnboardingViewModel(AuthService auth, CacheService cache, SettingsService settings,
        AmethystToolService amethyst, SteamService steam, PluginInstallerService installer, ToastService toast)
    {
        _auth = auth;
        _cache = cache;
        _settings = settings;
        _amethyst = amethyst;
        _steam = steam;
        _installer = installer;
        _toast = toast;
        _auth.AuthStateChanged += () =>
        {
            IsSignedIn = _auth.IsSignedIn;
            // A successful sign-in (browser or manual code) settles onboarding even when the overlay was
            // dismissed through "Use manual code"; quitting before that keeps it coming back.
            if (IsSignedIn) _cache.OnboardingComplete = true;
        };
        IsSignedIn = _auth.IsSignedIn;
    }

    /// <summary>Whether the overlay is visible. Set true by App on a fresh first launch.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Set by App: refresh the Home dashboard after onboarding applies its actions (so the mode
    /// and plugin status tiles reflect the fresh install).</summary>
    public Func<Task>? RefreshHome { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuest))]
    private bool _isSignedIn;
    public bool IsGuest => !IsSignedIn;

    [ObservableProperty] private bool _isSigningIn;

    // The two yes/no choices — both default to "yes".
    [ObservableProperty] private bool _applyRecommended = true;
    [ObservableProperty] private bool _installPlugin = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    private bool _isBusy;
    public bool NotBusy => !IsBusy;

    /// <summary>Sign-in error text (shown under the sign-in button); null when none.</summary>
    [ObservableProperty] private string? _statusLine;

    [RelayCommand]
    private void SetApplyRecommended(bool value) => ApplyRecommended = value;

    [RelayCommand]
    private void SetInstallPlugin(bool value) => InstallPlugin = value;

    [RelayCommand]
    private async Task SignIn()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        StatusLine = null;
        try { await _auth.SignInAsync(); }
        catch (Exception ex) { StatusLine = ex.Message; }
        finally { IsSigningIn = false; }
    }

    /// <summary>Shown under a failed sign-in: the Discord /login code box in Settings, the same path as the
    /// nav pane's button. The overlay covers the whole window, so it is closed first, but onboarding is NOT
    /// marked complete here: the choices below were never applied, so it comes back on the next launch unless
    /// a sign-in succeeds first (see the <c>AuthStateChanged</c> handler).</summary>
    [RelayCommand]
    private void UseManualCode()
    {
        IsOpen = false;
        _auth.OpenManualCode?.Invoke();
    }

    /// <summary>"Let's go!" — mark onboarding done, close the overlay immediately, then apply the chosen
    /// actions in the background. Closing first means a long-running (Steam-restarting) install can never
    /// leave the welcome dialog stuck.</summary>
    [RelayCommand]
    private void Finish()
    {
        if (IsBusy) return;
        bool applyRecommended = ApplyRecommended;
        bool installPlugin = InstallPlugin;

        _cache.OnboardingComplete = true; // seen — never show again
        IsOpen = false;                    // dismiss now, before any slow work

        if (applyRecommended || installPlugin)
            _ = ApplyChoicesAsync(applyRecommended, installPlugin);
    }

    /// <summary>Applies the recommended-settings / plugin choices in the background (best-effort, with
    /// toasts). Runs after the overlay is already closed.</summary>
    private async Task ApplyChoicesAsync(bool applyRecommended, bool installPlugin)
    {
        IsBusy = true;
        _toast.Show(Resources.Strings.Onboarding_Title, Resources.Strings.Onboarding_Applying);
        try
        {
            // Close Steam ONCE up front so both installs run against a stopped Steam, then relaunch it once
            // at the end — avoids the double restart of letting each installer manage Steam separately.
            // (The plugin installer only relaunches Steam if it was up when it ran; since we pre-stopped it,
            // it won't, and our StartSteam below is the single relaunch.)
            await Task.Run(_steam.StopSteam);

            if (applyRecommended)
            {
                // 1.10.2: no FastFetch here. Auto-downloading from the first source is the user's own toggle,
                // never a side effect of a pre-checked first-run box.
                var (ok, error) = await _amethyst.InstallAsync(null);
                if (!ok)
                    _toast.Show(Resources.Strings.Onboarding_Title, error ?? "", error: true);
            }

            if (installPlugin)
            {
                // The fork's own frontend, named explicitly: InstallAsync(null) would follow the ACTIVE source,
                // which is madoiscool/LTSP for anyone with an older install or a stored choice.
                var (ok, error) = await _installer.InstallSourceAsync(AppConfig.DefaultPluginSource, null);
                if (!ok)
                    _toast.Show(Resources.Strings.Onboarding_Title, error ?? "", error: true);
            }

            await Task.Run(_steam.StartSteam);
        }
        catch (Exception ex)
        {
            _toast.Show(Resources.Strings.Onboarding_Title, ex.Message, error: true);
        }
        finally
        {
            IsBusy = false;
            // Refresh the Home dashboard so the mode + plugin status tiles reflect what we just installed.
            if (RefreshHome is not null)
                try { await RefreshHome(); } catch { /* best effort */ }
        }
    }
}
