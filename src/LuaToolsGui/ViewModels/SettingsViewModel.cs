using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Models;
using Microsoft.Win32;

namespace LuaToolsGui.ViewModels;

/// <summary>A selectable UI language. <see cref="Tag"/> is the BCP-47 tag ("en", "zh-Hans") or null for
/// "follow the system display language".</summary>
public record LanguageOption(string Display, string? Tag)
{
    /// <summary>Short code for the language badge ("PT-BR", "EN"). "System default" shows the language it
    /// resolves to, by the same rule the app applies at startup.</summary>
    public string Code => (Tag ?? Program.MatchOsLanguage(System.Globalization.CultureInfo.InstalledUICulture))
        .ToUpperInvariant();

    /// <summary>The picker uses an ItemTemplate, so ComboBox.Text (what UIA reads out and what type-to-search
    /// matches) falls back to ToString: keep it the language name, not the record's member dump.</summary>
    public override string ToString() => Display;
}

/// <summary>A selectable accent ramp. <see cref="Id"/> matches <c>Themes.AccentPalette.Id</c> and is what
/// settings.json persists; <see cref="Display"/> is localised and must never be stored.</summary>
public sealed partial class AccentOption : ObservableObject
{
    public string Display { get; }
    public string Id { get; }
    public string SurfaceKey { get; }
    public string CardKey { get; }
    public string AccentKey { get; }
    public string FillKey { get; }

    [ObservableProperty] private bool _isSelected;

    public AccentOption(
        string display, string id,
        string surfaceKey, string cardKey, string accentKey, string fillKey)
    {
        Display = display;
        Id = id;
        SurfaceKey = surfaceKey;
        CardKey = cardKey;
        AccentKey = accentKey;
        FillKey = fillKey;
    }
}

/// <summary>A selectable DNS-over-HTTPS fallback mode. <see cref="Mode"/> is what settings.json persists;
/// <see cref="Display"/> is localised and must never be stored.</summary>
public record DnsModeOption(string Display, DnsMode Mode);

/// <summary>Top-level category tabs inside the Settings view.</summary>
public enum SettingsCategory
{
    General,
    InstallNetwork,
    BackupMaintenance,
    Appearance,
}

public partial class SettingsViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralCategory))]
    [NotifyPropertyChangedFor(nameof(IsInstallNetworkCategory))]
    [NotifyPropertyChangedFor(nameof(IsBackupMaintenanceCategory))]
    [NotifyPropertyChangedFor(nameof(IsAppearanceCategory))]
    private SettingsCategory _selectedCategory = SettingsCategory.General;

    public bool IsGeneralCategory
    {
        get => SelectedCategory == SettingsCategory.General;
        set { if (value) SelectedCategory = SettingsCategory.General; }
    }

    public bool IsInstallNetworkCategory
    {
        get => SelectedCategory == SettingsCategory.InstallNetwork;
        set { if (value) SelectedCategory = SettingsCategory.InstallNetwork; }
    }

    public bool IsBackupMaintenanceCategory
    {
        get => SelectedCategory == SettingsCategory.BackupMaintenance;
        set { if (value) SelectedCategory = SettingsCategory.BackupMaintenance; }
    }

    public bool IsAppearanceCategory
    {
        get => SelectedCategory == SettingsCategory.Appearance;
        set { if (value) SelectedCategory = SettingsCategory.Appearance; }
    }

    private readonly SettingsService _settings;
    private readonly AuthService _auth;
    private readonly SteamService _steam;
    private readonly HubcapService _hubcap;

    [ObservableProperty] private string? _displayName;
    [ObservableProperty] private string? _email;
    [ObservableProperty] private string? _avatarUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRealUser))]
    private bool _isGuest = true;

    public bool IsRealUser => !IsGuest;

    // ── Login-required redirect banner ─────────────────────────────
    /// <summary>Set by App when navigating here from a protected action. Null = banner hidden.</summary>
    [ObservableProperty] private string? _loginRequiredMessage;

    /// <summary>Redirect from a protected action. This VM is a singleton, so the last visit may have left a tab
    /// open where the banner and the sign-in button are collapsed: every redirect lands on General, even one
    /// repeating the message already shown (an unchanged property raises no change callback).</summary>
    public void ShowLoginRequired(string message)
    {
        LoginRequiredMessage = message;
        SelectedCategory = SettingsCategory.General;
    }

    [RelayCommand]
    private void DismissLoginRequired() => LoginRequiredMessage = null;

    // ── Bot-provisioned account re-link banner ──────────────────────
    /// <summary>True when the signed-in session is a Discord bot placeholder (@bot.lua.tools).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBotLinkBanner))]
    private bool _isBotProvisioned;

    /// <summary>Session-only — resets next launch so the banner re-checks on every startup.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBotLinkBanner))]
    private bool _botBannerDismissed;

    public bool ShowBotLinkBanner => false;

    // ── Steam location ──────────────────────────────────────────────
    [ObservableProperty] private string _steamPath = "";
    [ObservableProperty] private bool _isSteamOverridden;
    [ObservableProperty] private string _steamSource = "";
    [ObservableProperty] private string? _steamWarning;

    // ── Install behavior ────────────────────────────────────────────
    /// <summary>Auto Update Apps (Don't Lock Manifests). Persisted via SettingsService.</summary>
    [ObservableProperty] private bool _autoUpdateApps;

    partial void OnAutoUpdateAppsChanged(bool value) => _settings.AutoUpdateApps = value;

    /// <summary>FastFetch: auto-download from the first available source. Same persisted setting the Add
    /// screen's toggle drives (both read/write SettingsService.FastFetch).</summary>
    [ObservableProperty] private bool _fastFetch;

    partial void OnFastFetchChanged(bool value) => _settings.FastFetch = value;

    // ── Network ─────────────────────────────────────────────────────
    public ObservableCollection<DnsModeOption> DnsModeOptions { get; } =
    [
        new(Resources.Strings.Settings_Dns_Auto, DnsMode.Auto),
        new(Resources.Strings.Settings_Dns_Always, DnsMode.Always),
        new(Resources.Strings.Settings_Dns_Never, DnsMode.Never),
    ];

    [ObservableProperty] private DnsModeOption _selectedDnsMode = null!;

    // SettingsService.DnsMode saves settings.json AND publishes to DnsFallbackSession.Shared; the handler
    // reads the mode per request (getMode), so the change is live — no relaunch.
    partial void OnSelectedDnsModeChanged(DnsModeOption value)
    {
        if (value is not null) _settings.DnsMode = value.Mode;
    }

    /// <summary>One of the DNS option cards was picked.</summary>
    [RelayCommand]
    private void SelectDnsMode(DnsModeOption? option)
    {
        if (option is not null) SelectedDnsMode = option;
    }

    // ── Startup behavior ────────────────────────────────────────────
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "LuaTools";

    /// <summary>Launch the app on Windows sign-in (writes HKCU …\Run). Persisted via SettingsService.</summary>
    [ObservableProperty] private bool _startWithWindows;

    /// <summary>Set by App: show an error toast for a change Settings could not apply.</summary>
    public Action<string>? ReportError { get; set; }

    /// <summary>Writes (true) or clears (false) the Run value; throws when Windows refuses. Test seam.</summary>
    internal Action<bool> WriteRunKey { get; init; } = WriteRunKeyToRegistry;

    partial void OnStartWithWindowsChanged(bool value)
    {
        try { WriteRunKey(value); }
        catch (Exception ex)
        {
            AppLog.Log($"Settings: run-at-startup registry write failed: {ex.GetType().Name}: {ex.Message}");
            // Not applied: put the toggle back so it shows what Windows will really do at sign-in, and say why.
            // Before, the switch stayed on (and was saved on) while nothing was registered.
            _startWithWindows = !value;
            OnPropertyChanged(nameof(StartWithWindows));
            ReportError?.Invoke(string.Format(Resources.Strings.Amethyst_Setting_Toast_Failed, ex.Message));
            return;
        }
        _settings.StartWithWindows = value;
    }

    /// <summary>
    /// At startup: a saved "Start with Windows" whose Run entry is missing (an older build saved it while the
    /// registry write was failing silently, or something cleaned the key) is registered again. It only ever
    /// adds: an entry that is present is left alone, and a saved "off" never touches the key. Best effort: a
    /// registry that refuses is logged and must never delay or break the start.
    /// </summary>
    internal static void ReconcileRunKey(bool saved, Func<bool> isRegistered, Action<bool> write)
    {
        if (!saved) return;
        try { if (!isRegistered()) write(true); }
        catch (Exception ex) { AppLog.Log($"Settings: run-at-startup reconcile failed: {ex.GetType().Name}: {ex.Message}"); /* the saved choice stays; the toggle retries next start */ }
    }

    internal static bool IsRunKeyRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(RunValueName) is not null;
    }

    internal static void ReconcileRunKey(SettingsService settings) =>
        ReconcileRunKey(settings.StartWithWindows, IsRunKeyRegistered, WriteRunKeyToRegistry);

    private static void WriteRunKeyToRegistry(bool enable)
    {
        // CreateSubKey, not OpenSubKey: a missing Run key used to make this a silent no-op.
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enable)
            // --minimized: start silently in the tray on sign-in so it just serves the
            // local backend (127.0.0.1:6767) for the Steam plugin without stealing focus.
            key.SetValue(RunValueName, $"\"{Environment.ProcessPath}\" --minimized");
        else
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
    }

    /// <summary>What the window's close button does, as an index into <see cref="CloseChoice"/>. Persisted via
    /// SettingsService.</summary>
    [ObservableProperty] private int _closeChoiceIndex;

    partial void OnCloseChoiceIndexChanged(int value)
    {
        if (value < 0) return; // no selection is not a choice
        _settings.CloseChoice = (CloseChoice)value;
        if (value != (int)CloseChoice.Tray) RequestShowWindow?.Invoke(); // restore a window hidden in the tray
    }

    /// <summary>Set by App: restore the main window from the tray (used when the tray option is left).</summary>
    public Action? RequestShowWindow { get; set; }

    // ── Appearance ──────────────────────────────────────────────────
    /// <summary>Glass effect on the main window (Acrylic behind the title bar and nav rail). Persisted via
    /// SettingsService; applied live through <see cref="ApplyGlass"/>, no relaunch.</summary>
    [ObservableProperty] private bool _enableGlassmorphism;

    partial void OnEnableGlassmorphismChanged(bool value)
    {
        // Persist BEFORE applying, same order as the accent: if the window call throws, the choice is kept.
        _settings.EnableGlassmorphism = value;
        ApplyGlass?.Invoke(value);
    }

    /// <summary>Set by App to the main window's ApplyGlass. Left null in tests, which is what lets the
    /// persistence above be exercised without a window.</summary>
    public Action<bool>? ApplyGlass { get; set; }

    // ── Language ────────────────────────────────────────────────────
    /// <summary>Available UI languages (native endonyms, matching Steam's list). "System default"
    /// (null tag) follows Windows. Languages whose .resx isn't present fall back to English.</summary>
    public ObservableCollection<LanguageOption> LanguageOptions { get; } =
    [
        new(Resources.Strings.Settings_Language_SystemDefault, null),
        new("English", "en"),
        new("简体中文", "zh-Hans"),
        new("繁體中文", "zh-Hant"),
        new("日本語", "ja"),
        new("한국어", "ko"),
        new("Español (España)", "es"),
        new("Español (Latinoamérica)", "es-419"),
        new("Português (Brasil)", "pt-BR"),
        new("Português (Portugal)", "pt-PT"),
        new("Français", "fr"),
        new("Deutsch", "de"),
        new("Italiano", "it"),
        new("Nederlands", "nl"),
        new("Polski", "pl"),
        new("Русский", "ru"),
        new("Українська", "uk"),
        new("العربية", "ar"),
        new("Čeština", "cs"),
        new("Magyar", "hu"),
        new("Română", "ro"),
        new("Türkçe", "tr"),
        new("Ελληνικά", "el"),
        new("Български", "bg"),
        new("ไทย", "th"),
        new("Tiếng Việt", "vi"),
        new("Bahasa Indonesia", "id"),
        new("Dansk", "da"),
        new("Suomi", "fi"),
        new("Norsk", "nb"),
        new("Svenska", "sv"),
    ];

    [ObservableProperty] private LanguageOption _selectedLanguage = null!;

    private bool _suppressLanguagePrompt; // true during ctor init so we don't prompt on first bind

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (value is null || _suppressLanguagePrompt) return;
        _settings.Language = value.Tag; // null = follow system
        // The whole UI is built with parse-time x:Static resources, so a relaunch is needed to re-read it.
        RequestRestartPrompt?.Invoke();
    }

    // ── Accent colour ───────────────────────────────────────────────

    private static AccentOption BuildAccentOption(string display, Themes.AccentPalette palette) =>
        new(display, palette.Id, palette.Neutrals.SurfaceBaseKey, palette.Neutrals.SurfaceRaisedKey,
            palette.PrimaryKey, palette.FillKey);

    /// <summary>Selectable accent ramps. <see cref="AccentOption.Id"/> is what settings.json stores;
    /// the display name is localised, the id never is.</summary>
    public ObservableCollection<AccentOption> AccentOptions { get; } =
    [
        BuildAccentOption(Resources.Strings.Settings_Accent_Amethyst, Themes.AccentPalette.Amethyst),
        BuildAccentOption(Resources.Strings.Settings_Accent_Green, Themes.AccentPalette.Green),
        BuildAccentOption(Resources.Strings.Settings_Accent_Red, Themes.AccentPalette.Red),
        BuildAccentOption(Resources.Strings.Settings_Accent_Charcoal, Themes.AccentPalette.Charcoal),
    ];

    /// <summary>The currently selected palette card. Updating it applies and persists immediately.</summary>
    [ObservableProperty] private AccentOption _selectedAccent = null!;

    /// <summary>The accent actually painted right now.</summary>
    [ObservableProperty] private string _appliedAccentId = Themes.AccentPalette.Amethyst.Id;

    // Startup assigns the backing field (LoadFromSettings), which never reaches this hook: only a real
    // selection applies and persists.
    partial void OnSelectedAccentChanged(AccentOption value)
    {
        if (value is not null)
            ApplyAccentSelection(value);
    }

    /// <summary>Set by App to the real repaint. Left null in tests, which is what lets the selection and
    /// persistence logic below be exercised without a live Application.</summary>
    public Action<Themes.AccentPalette>? ApplyAccentPalette { get; set; }

    /// <summary>Select a palette swatch card and apply it immediately.</summary>
    [RelayCommand]
    private void SelectAccent(AccentOption? option)
    {
        if (option is null) return;
        if (!ReferenceEquals(SelectedAccent, option))
            SelectedAccent = option;
        else
            ApplyAccentSelection(option);
    }

    private void ApplyAccentSelection(AccentOption option)
    {
        foreach (var item in AccentOptions)
            item.IsSelected = ReferenceEquals(item, option);

        if (string.Equals(option.Id, AppliedAccentId, StringComparison.OrdinalIgnoreCase))
            return;

        var palette = Themes.AccentPalette.FromId(option.Id);

        // Persist BEFORE painting. If the repaint throws, the user has still chosen, and the next launch
        // comes up in the colour they picked rather than silently reverting.
        _settings.AccentColor = palette.Id;
        AppliedAccentId = palette.Id;
        ApplyAccentPalette?.Invoke(palette);
    }

    /// <summary>Set by App so the guest "Sign in" button can run the Discord flow.</summary>
    public Func<Task>? RequestSignIn { get; set; }

    /// <summary>Set by App: actually relaunch the app (used after a language change).</summary>
    public Action? RequestRestart { get; set; }

    /// <summary>Show the "language changed — restart now?" toast. Wired here so the VM stays UI-agnostic;
    /// App provides the toast + restart action.</summary>
    public Action? RequestRestartPrompt { get; set; }

    public SettingsViewModel(SettingsService settings, AuthService auth, SteamService steam, HubcapService hubcap)
    {
        _settings = settings;
        _auth = auth;
        _steam = steam;
        _hubcap = hubcap;
        _auth.AuthStateChanged += RefreshAccount;
        RefreshAccount();
        RefreshSteam();
        RefreshSaveBackupFolder();
        RefreshCustomSaveFolders();
        _autoUpdateApps = settings.AutoUpdateApps; // init from saved value (default ON) without triggering Save
        _fastFetch = settings.FastFetch;
        _selectedDnsMode = DnsModeOptions.First(o => o.Mode == settings.DnsMode); // field init: no write-back
        _startWithWindows = settings.StartWithWindows; // default OFF — init without triggering the registry write
        _closeChoiceIndex = (int)settings.CloseChoice;
        _enableGlassmorphism = settings.EnableGlassmorphism; // default ON — init without re-applying or saving
        _hubcapIsKeyConfigured = !string.IsNullOrEmpty(settings.HubcapApiKey);
        if (settings.HubcapKeyIsSessionOnly) // legacy plaintext key scrubbed from disk at startup
            ShowHubcapStatus(Resources.Strings.Settings_HubcapKeySessionOnly, isError: true);

        // Select the saved language (or "System default") without firing the restart prompt.
        _suppressLanguagePrompt = true;
        _selectedLanguage = LanguageOptions.FirstOrDefault(o => o.Tag == settings.Language) ?? LanguageOptions[0];
        _suppressLanguagePrompt = false;

        // Same shape: reflect the saved accent without writing it straight back out.
        string activeAccent = Themes.AccentPalette.FromId(settings.AccentColor).Id;
        _selectedAccent = AccentOptions.First(o => o.Id == activeAccent);
        _selectedAccent.IsSelected = true;
        _appliedAccentId = activeAccent;
    }

    private void RefreshSteam()
    {
        string? path = _steam.EffectivePath;
        IsSteamOverridden = _steam.IsOverridden;
        SteamPath = path ?? Resources.Strings.Settings_SteamNotFound;
        SteamSource = IsSteamOverridden ? Resources.Strings.Settings_SteamSource_Custom
            : path is null ? Resources.Strings.Settings_SteamSource_NotFound
            : Resources.Strings.Settings_SteamSource_Auto;
        SteamWarning = path is not null && !_steam.IsValid ? Resources.Strings.Settings_SteamWarning_NoExe : null;
    }

    public void RefreshAccount()
    {
        IsGuest = _auth.IsGuest;
        DisplayName = _auth.DisplayName;
        Email = _auth.Email;
        AvatarUrl = _auth.AvatarUrl;
        IsBotProvisioned = _auth.IsBotProvisioned;
        if (!IsGuest) LoginRequiredMessage = null;
    }

    /// <summary>Hide the re-link banner for this session (returns next launch if still a bot account).</summary>
    [RelayCommand]
    private void DismissBotBanner() => BotBannerDismissed = true;

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (RequestSignIn is not null) await RequestSignIn();
    }

    // ── Discord bot code sign-in ────────────────────────────────────

    /// <summary>The 6-char code the user typed from the Discord <c>/login</c> DM.</summary>
    [ObservableProperty] private string _codeInput = "";

    /// <summary>True while redeeming — disables the Redeem button via <see cref="CanRedeemCode"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRedeemCode))]
    private bool _isRedeemingCode;

    /// <summary>Error shown under the code box (expired/invalid/server). Null = hidden.</summary>
    [ObservableProperty] private string? _codeError;

    public bool CanRedeemCode => !IsRedeemingCode;

    /// <summary>Raised when something sent the user here for the code box (a cancelled browser sign-in).
    /// The view may not exist yet, so the request is also kept until the view takes it.</summary>
    public event Action? FocusCodeRequested;

    private bool _focusCodePending;

    public void RequestCodeFocus()
    {
        SelectedCategory = SettingsCategory.General;
        _focusCodePending = true;
        FocusCodeRequested?.Invoke();
    }

    /// <summary>True once per request; the view calls it when it is ready to move focus.</summary>
    public bool TakeCodeFocusRequest()
    {
        bool pending = _focusCodePending;
        _focusCodePending = false;
        return pending;
    }

    /// <summary>Redeem the Discord bot code for a session (no browser needed).</summary>
    [RelayCommand]
    private async Task SignInWithCodeAsync()
    {
        string code = CodeInput.Trim();
        if (code.Length != 6) return;

        IsRedeemingCode = true;
        CodeError = null;
        try
        {
            await _auth.SignInWithCodeAsync(code);
            CodeInput = "";
        }
        catch (Exception ex)
        {
            CodeError = ex.Message;
        }
        finally
        {
            IsRedeemingCode = false;
        }
    }

    [RelayCommand]
    private void OverrideSteamFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Resources.Strings.Settings_ChooseSteamFolder,
            InitialDirectory = _steam.EffectivePath ?? "",
        };
        if (dialog.ShowDialog() == true)
        {
            _settings.SteamPathOverride = dialog.FolderName;
            RefreshSteam();
        }
    }

    /// <summary>Where save backups are written: the custom folder or the %AppData% default.</summary>
    [ObservableProperty] private string _saveBackupFolder = "";
    [ObservableProperty] private bool _isSaveBackupFolderCustom;

    private void RefreshSaveBackupFolder()
    {
        SaveBackupFolder = _settings.EffectiveSaveBackupFolder;
        IsSaveBackupFolderCustom = _settings.SaveBackupFolder is not null;
    }

    [RelayCommand]
    private void ChangeSaveBackupFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Resources.Strings.Settings_ChooseSaveBackupFolder,
            InitialDirectory = System.IO.Directory.Exists(SaveBackupFolder) ? SaveBackupFolder : "",
        };
        if (dialog.ShowDialog() != true) return;

        _settings.SaveBackupFolder = dialog.FolderName;
        RefreshSaveBackupFolder();
    }

    [RelayCommand]
    private void ResetSaveBackupFolder()
    {
        _settings.SaveBackupFolder = null;
        RefreshSaveBackupFolder();
    }

    [RelayCommand]
    private void OpenSaveBackupFolder()
    {
        string dir = _settings.EffectiveSaveBackupFolder;
        System.IO.Directory.CreateDirectory(dir);
        SteamService.OpenFolder(dir);
    }

    // ── Custom save folders (per appid) ─────────────────────────────
    /// <summary>One folder registered for a game whose saves the automatic detection cannot find.</summary>
    public sealed record CustomSaveFolderRow(long AppId, string Path);

    public ObservableCollection<CustomSaveFolderRow> CustomSaveFolders { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomSaveFolderCommand))]
    private string _newCustomSaveAppId = "";

    [ObservableProperty] private string? _customSaveFolderError;

    private void RefreshCustomSaveFolders()
    {
        CustomSaveFolders.Clear();
        foreach (var (appId, path) in _settings.AllCustomSaveFolders()) CustomSaveFolders.Add(new CustomSaveFolderRow(appId, path));
        OnPropertyChanged(nameof(HasNoCustomSaveFolders));
    }

    /// <summary>Drives the "no custom folders yet" line above the add bar.</summary>
    public bool HasNoCustomSaveFolders => CustomSaveFolders.Count == 0;

    private bool CanAddCustomSaveFolder() => long.TryParse(NewCustomSaveAppId.Trim(), out long id) && id > 0;

    [RelayCommand(CanExecute = nameof(CanAddCustomSaveFolder))]
    private void AddCustomSaveFolder()
    {
        var dialog = new OpenFolderDialog { Title = Resources.Strings.Saves_PickFolderTitle };
        if (dialog.ShowDialog() != true) return;

        bool added = _settings.AddCustomSaveFolder(long.Parse(NewCustomSaveAppId.Trim()), dialog.FolderName);
        CustomSaveFolderError = added ? null : Resources.Strings.Saves_Toast_FolderRefused;
        if (added) NewCustomSaveAppId = "";
        RefreshCustomSaveFolders();
    }

    [RelayCommand]
    private void RemoveCustomSaveFolder(CustomSaveFolderRow row)
    {
        _settings.RemoveCustomSaveFolder(row.AppId, row.Path);
        RefreshCustomSaveFolders();
    }

    [RelayCommand]
    private void ClearSteamOverride()
    {
        _settings.SteamPathOverride = null;
        RefreshSteam();
    }

    [RelayCommand]
    private void OpenSteamFolder()
    {
        string? path = _steam.EffectivePath;
        if (path is not null && System.IO.Directory.Exists(path))
            SteamService.OpenFolder(path);
    }

    [RelayCommand]
    private void OpenWebsite() =>
        Process.Start(SteamService.ShellOpenStartInfo(AppConfig.ApiBaseUrl));

    [RelayCommand]
    private void OpenHubcap() =>
        Process.Start(SteamService.ShellOpenStartInfo(AppConfig.HubcapBaseUrl));

    [RelayCommand]
    private void SignOut() => _auth.SignOut();

    // ── Hubcap key management ───────────────────────────────────────

    /// <summary>Called by the View when loaded — auto-refreshes stats if a key is saved.</summary>
    public void OnViewLoaded()
    {
        if (HubcapIsKeyConfigured)
            RefreshHubcapStatsCommand.Execute(null);
        // Re-sync FastFetch in case the Add screen's toggle changed it this session (both are singletons
        // that only read the setting at construction). No-op if unchanged; a real change writes back the
        // same value, so no feedback loop.
        FastFetch = _settings.FastFetch;
    }
}
