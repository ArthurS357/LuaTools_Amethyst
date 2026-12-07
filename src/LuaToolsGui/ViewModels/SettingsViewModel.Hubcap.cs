using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Models;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>Where the saved Hubcap key stands: drives the status pill at the top of the Hubcap card.</summary>
public enum HubcapKeyState
{
    NoKey,
    Checking,
    Active,
    ExpiringSoon,
    Expired,
}

/// <summary>Settings → General → Hubcap: the saved key, its usage, its expiry and the add / replace / clear flow.</summary>
public partial class SettingsViewModel
{
    // ── Hubcap API key ──────────────────────────────────────────────
    /// <summary>The key the user is typing/pasting. Starts blank — the saved key is never shown back.</summary>
    [ObservableProperty] private string _hubcapKeyInput = "";

    /// <summary>Status line under the key box (usage/expiry on success, or an error). Null = hidden.</summary>
    [ObservableProperty] private string? _hubcapKeyStatus;

    /// <summary>Colour for the status line: red on error, green on success. Holds a theme resource KEY
    /// (resolved by ResourceKeyToBrushConverter), not a literal — see Themes/Colors.xaml.</summary>
    [ObservableProperty] private string _hubcapKeyStatusColor = "SuccessBrush";
    /// <summary>True when a key is saved in settings (drives the "Clear" button + "configured" label).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HubcapStatsPending))]
    private bool _hubcapIsKeyConfigured;

    /// <summary>True while validating (disables the buttons via <see cref="CanEditHubcapKey"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditHubcapKey))]
    private bool _isValidatingHubcapKey;

    public bool CanEditHubcapKey => !IsValidatingHubcapKey;

    [ObservableProperty] private bool _isRefreshingHubcapStats;

    /// <summary>Latest stats for the saved key. Null = not loaded / no key / error.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HubcapStatsPending))]
    [NotifyPropertyChangedFor(nameof(HubcapUsagePercent))]
    [NotifyPropertyChangedFor(nameof(HubcapExpiryWarning))]
    [NotifyPropertyChangedFor(nameof(HubcapExpiryWarningColor))]
    private HubcapStats? _hubcapStats;

    /// <summary>Progress bar fill 0.0–1.0.</summary>
    public double HubcapUsagePercent =>
        HubcapStats is { DailyLimit: > 0 } ? (double)HubcapStats.DailyUsage / HubcapStats.DailyLimit : 0;

    /// <summary>Stats not yet loaded for a configured key → show the "Loading…" placeholder + indeterminate bar.</summary>
    public bool HubcapStatsPending => HubcapIsKeyConfigured && HubcapStats is null;

    /// <summary>
    /// Expiry state of the saved key, or null when there is nothing to say.
    ///
    /// <para>
    /// Null covers three distinct situations that all warrant the same silence: no key, a stats call that
    /// has not landed (or failed, which leaves <see cref="HubcapStats"/> null), and a key Hubcap reports
    /// no expiry for. A warning about a key that is actually fine is worse than no warning at all — it
    /// teaches the user to ignore the one that matters — so anything short of a parsed date shows nothing.
    /// </para>
    /// </summary>
    private HubcapKeyExpiry? Expiry =>
        HubcapStats is { } stats ? HubcapKeyExpiry.Evaluate(stats.ApiKeyExpiresAt, DateTimeOffset.UtcNow) : null;

    /// <summary>The unprompted expiry warning, or null to show nothing. Drives both the wording and, via
    /// NullToCollapsed, whether the row is on screen at all — one property, so the two cannot disagree.</summary>
    public string? HubcapExpiryWarning => Expiry is { IsWarning: true } e ? DescribeExpiry(e) : null;

    /// <summary>Theme resource KEY for the warning row (resolved by ResourceKeyToBrushConverter, same as
    /// <see cref="HubcapKeyStatusColor"/>). Red once the key is dead, amber while it still works.</summary>
    public string HubcapExpiryWarningColor =>
        Expiry is { HasExpired: true } ? "DangerBrush" : "WarningBrush";

    // ── Hubcap card (1.10.2): status pill, days left, validity, daily quota, replace flow ──

    partial void OnHubcapStatsChanged(HubcapStats? value) => NotifyHubcapCard();

    partial void OnHubcapIsKeyConfiguredChanged(bool value) => NotifyHubcapCard();

    private void NotifyHubcapCard()
    {
        OnPropertyChanged(nameof(HubcapState));
        OnPropertyChanged(nameof(HubcapStatusLabel));
        OnPropertyChanged(nameof(HubcapStatusBrushKey));
        OnPropertyChanged(nameof(HubcapDaysLabel));
        OnPropertyChanged(nameof(HubcapValidUntilText));
        OnPropertyChanged(nameof(HubcapUsageLabel));
        OnPropertyChanged(nameof(ShowHubcapKeyInput));
    }

    /// <summary>No key, waiting for the first stats call, or what the expiry says. A key Hubcap reports no
    /// expiry for is Active: same rule as <see cref="HubcapExpiryWarning"/>, no date means no alarm.</summary>
    public HubcapKeyState HubcapState =>
        !HubcapIsKeyConfigured ? HubcapKeyState.NoKey
        : HubcapStats is null ? HubcapKeyState.Checking
        : Expiry switch
        {
            { HasExpired: true } => HubcapKeyState.Expired,
            { IsWarning: true } => HubcapKeyState.ExpiringSoon,
            _ => HubcapKeyState.Active,
        };

    public string HubcapStatusLabel => HubcapState switch
    {
        HubcapKeyState.NoKey => Resources.Strings.Settings_Hubcap_Status_NoKey,
        HubcapKeyState.Checking => Resources.Strings.Common_Loading,
        HubcapKeyState.Expired => Resources.Strings.Settings_Hubcap_Status_Expired,
        HubcapKeyState.ExpiringSoon => Resources.Strings.Settings_Hubcap_Status_ExpiringSoon,
        _ => Resources.Strings.Settings_Hubcap_Status_Active,
    };

    /// <summary>Theme resource KEY for the status pill (ResourceKeyToBrushConverter), like <see cref="HubcapExpiryWarningColor"/>.</summary>
    public string HubcapStatusBrushKey => HubcapState switch
    {
        HubcapKeyState.Active => "SuccessBrush",
        HubcapKeyState.ExpiringSoon => "WarningBrush",
        HubcapKeyState.Expired => "DangerBrush",
        _ => "TextMutedBrush",
    };

    /// <summary>"2 days left" / "1 day left" / "Expires today" / "Expired"; null (badge collapsed) when there is no date.</summary>
    public string? HubcapDaysLabel => Expiry switch
    {
        null => null,
        { HasExpired: true } => Resources.Strings.Settings_Hubcap_Status_Expired,
        { DaysRemaining: 0 } => Resources.Strings.Settings_Hubcap_ExpiresToday,
        { DaysRemaining: 1 } => Resources.Strings.Settings_Hubcap_OneDayLeft,
        { } e => string.Format(CultureInfo.CurrentCulture, Resources.Strings.Settings_Hubcap_DaysLeft, e.DaysRemaining),
    };

    /// <summary>"Valid until 2026-12-08" (invariant date, see <see cref="HubcapKeyExpiry.ExpiresOn"/>), or a note
    /// that Hubcap sent none. Null until the first stats call lands.</summary>
    public string? HubcapValidUntilText =>
        HubcapStats is null ? null
        : Expiry is { } e ? string.Format(CultureInfo.CurrentCulture, Resources.Strings.Settings_Hubcap_ValidUntil, e.ExpiresOn)
        : Resources.Strings.Settings_Hubcap_NoExpiry;

    /// <summary>"7 / 25 today", or the loading text until the first stats call lands.</summary>
    public string HubcapUsageLabel =>
        HubcapStats is { } s
            ? string.Format(CultureInfo.CurrentCulture, Resources.Strings.Settings_Hubcap_UsageToday, s.DailyUsage, s.DailyLimit)
            : Resources.Strings.Common_Loading;

    /// <summary>True while the user replaces a saved key. The saved key keeps working until the new one validates.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHubcapKeyInput))]
    private bool _isReplacingHubcapKey;

    /// <summary>The paste-and-validate row: always without a key, and on demand to replace one.</summary>
    public bool ShowHubcapKeyInput => !HubcapIsKeyConfigured || IsReplacingHubcapKey;

    [RelayCommand]
    private void BeginReplaceHubcapKey()
    {
        HubcapKeyInput = "";
        HubcapKeyStatus = null;
        IsReplacingHubcapKey = true;
    }

    [RelayCommand]
    private void CancelReplaceHubcapKey()
    {
        // A validation still in flight must not save the key the user just backed out of.
        ValidateAndSaveHubcapKeyCommand.Cancel();
        HubcapKeyInput = "";
        HubcapKeyStatus = null;
        IsReplacingHubcapKey = false;
    }

    /// <summary>Re-fetch usage stats for the saved key. Silent no-op if no key is saved.</summary>
    [RelayCommand]
    private async Task RefreshHubcapStatsAsync(CancellationToken ct)
    {
        string? key = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(key)) return;

        IsRefreshingHubcapStats = true;
        try
        {
            // A refresh that fails leaves the previous numbers up rather than blanking the card: stale
            // usage is more useful than none, and the card is the only content once a key is configured.
            var result = await _hubcap.GetStatsAsync(key, ct);
            // Cleared or replaced while the call was out: these numbers belong to a key that is gone.
            if (!string.Equals(_settings.HubcapApiKey, key, StringComparison.Ordinal)) return;
            if (result is HubcapResult<HubcapStats>.Ok ok)
            {
                HubcapStats = ok.Value;
                // An earlier refresh error is stale now; the DPAPI note and a replace in progress keep theirs.
                if (!_settings.HubcapKeyIsSessionOnly && !IsReplacingHubcapKey) HubcapKeyStatus = null;
            }
            // No numbers at all and the call failed: say why instead of leaving the pill on "Loading…".
            else if (HubcapStats is null) ShowHubcapStatus(DescribeKeyFailure(result), isError: true);
        }
        catch (OperationCanceledException)
        {
            // Command re-run or cancelled — keep whatever stats are on screen rather than blanking them.
        }
        catch (Exception ex)
        {
            AppLog.Log($"Settings: Hubcap stats load failed: {ex.GetType().Name}: {ex.Message}");
            HubcapStats = null;
        }
        finally
        {
            IsRefreshingHubcapStats = false;
            // Days left and the expiry warning read the clock: re-read them even when the stats did not change.
            NotifyHubcapCard();
            OnPropertyChanged(nameof(HubcapExpiryWarning));
            OnPropertyChanged(nameof(HubcapExpiryWarningColor));
        }
    }

    /// <summary>Validate the typed key (format first, then a live stats call) and, if good, save it.</summary>
    [RelayCommand]
    private async Task ValidateAndSaveHubcapKeyAsync(CancellationToken ct)
    {
        string key = HubcapKeyInput.Trim();

        if (!HubcapService.IsValidKeyFormat(key))
        {
            ShowHubcapStatus(Resources.Strings.Settings_HubcapKeyBad, isError: true);
            return;
        }

        IsValidatingHubcapKey = true;
        try
        {
            var result = await _hubcap.GetStatsAsync(key, ct);
            // Cancel / Clear pressed while Hubcap answered: the user no longer wants this key saved.
            ct.ThrowIfCancellationRequested();
            if (result is not HubcapResult<HubcapStats>.Ok ok)
            {
                // The reason the result type exists. Saying "invalid key" for what was actually a dropped
                // connection is what made users delete a working credential and go hunting for a new one.
                ShowHubcapStatus(DescribeKeyFailure(result), isError: true);
                return;
            }

            _settings.HubcapApiKey = key;
            // A replaced key must not inherit the old one's availability answers (same reason as Clear).
            _hubcap.ClearStatusCache();
            IsReplacingHubcapKey = false;
            HubcapIsKeyConfigured = true;
            HubcapKeyInput = "";
            HubcapKeyStatus = null;
            HubcapStats = ok.Value;
            // DPAPI failed: the key works this session but was not written to disk. Say so.
            if (_settings.HubcapKeyIsSessionOnly)
                ShowHubcapStatus(Resources.Strings.Settings_HubcapKeySessionOnly, isError: true);
        }
        catch (OperationCanceledException)
        {
            // Cancelled mid-validation — nothing was saved, so just drop back to the input with no message.
        }
        finally
        {
            IsValidatingHubcapKey = false;
        }
    }

    /// <summary>Forget the saved key and reset the status line.</summary>
    [RelayCommand]
    private void ClearHubcapKey()
    {
        ValidateAndSaveHubcapKeyCommand.Cancel();
        RefreshHubcapStatsCommand.Cancel();
        _settings.HubcapApiKey = null;
        // Availability answers were given for the key being removed. Leaving them cached would let the
        // next key — or no key at all — inherit the previous one's view of what's downloadable.
        _hubcap.ClearStatusCache();
        IsReplacingHubcapKey = false;
        HubcapIsKeyConfigured = false;
        HubcapKeyInput = "";
        HubcapKeyStatus = null;
        HubcapStats = null;
    }

    /// <summary>Why a key check failed, in the user's language. Only reached for non-Ok results, so the
    /// Ok arm is unreachable rather than merely unused — hence its throw.</summary>
    private static string DescribeKeyFailure(HubcapResult<HubcapStats> result) => result switch
    {
        HubcapResult<HubcapStats>.Unauthorized => Resources.Strings.Settings_HubcapKeyRejected,
        HubcapResult<HubcapStats>.Offline => Resources.Strings.Settings_HubcapKeyOffline,
        HubcapResult<HubcapStats>.RateLimited => Resources.Strings.Settings_HubcapKeyRateLimited,
        // NotFound and Failed both mean Hubcap answered but not with stats — the key itself is not
        // implicated, so the wording stays the old non-committal one rather than blaming it.
        _ => Resources.Strings.Settings_HubcapKeyError,
    };

    private void ShowHubcapStatus(string text, bool isError)
    {
        HubcapKeyStatus = text;
        HubcapKeyStatusColor = isError ? "DangerBrush" : "SuccessBrush";
    }

    /// <summary>Wording for a key that is expired or nearly so. Only reached for <c>IsWarning</c> states,
    /// so the "plenty of time left" case has no arm here rather than an unused one.</summary>
    private static string DescribeExpiry(HubcapKeyExpiry expiry) => expiry switch
    {
        { HasExpired: true } => string.Format(Resources.Strings.Settings_HubcapExpiryExpired, expiry.ExpiresOn),
        // Under 24 hours left. "expires in 0 days" is what the plural arm would produce, which is why this
        // is a separate string rather than a special case of it.
        { DaysRemaining: 0 } => string.Format(Resources.Strings.Settings_HubcapExpiryToday, expiry.ExpiresOn),
        _ => string.Format(Resources.Strings.Settings_HubcapExpirySoon, expiry.DaysRemaining, expiry.ExpiresOn),
    };
}
