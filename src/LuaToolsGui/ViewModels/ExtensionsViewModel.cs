using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>Top-level tab selection inside the unified Extensions panel.</summary>
public enum ExtensionsTab
{
    Mode,
    Plugin,
}

/// <summary>Coordinates active tab state between the Mode backend and Store-page Plugin subviews.</summary>
public sealed partial class ExtensionsViewModel : ObservableObject
{
    /// <summary>
    /// The update dots read the status checks the app already makes (Home tile, Plugin page, Mode card,
    /// startup warm-up) through the services' <c>UpdateAvailabilityChanged</c>: no request of their own, and
    /// a successful install clears them through the refresh it already runs. Both services are optional so
    /// a page test can build the panel without them; no service, no dot. No <paramref name="settings"/>: the
    /// header starts expanded and the choice is not saved.
    /// </summary>
    public ExtensionsViewModel(AmethystToolService? amethyst = null, PluginInstallerService? plugin = null,
        SettingsService? settings = null)
    {
        _settings = settings;
        _isHeaderCollapsed = settings?.ExtensionsHeaderCollapsed ?? false;
        if (amethyst is not null)
            amethyst.UpdateAvailabilityChanged += available => OnUi(() => HasModeUpdate = available);
        if (plugin is not null)
            plugin.UpdateAvailabilityChanged += available => OnUi(() => HasPluginUpdate = available);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeTab))]
    [NotifyPropertyChangedFor(nameof(IsPluginTab))]
    [NotifyPropertyChangedFor(nameof(CompactHeaderText))]
    private ExtensionsTab _selectedTab = ExtensionsTab.Mode;

    private readonly SettingsService? _settings;

    /// <summary>Title, subtitle and tabs hidden down to one line (saved in settings.json).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderToggleLabel))]
    private bool _isHeaderCollapsed;

    partial void OnIsHeaderCollapsedChanged(bool value)
    {
        if (_settings is not null) _settings.ExtensionsHeaderCollapsed = value;
    }

    [RelayCommand]
    private void ToggleHeader() => IsHeaderCollapsed = !IsHeaderCollapsed;

    /// <summary>Accessible name / tooltip of the hide / show button: says what a click does.</summary>
    public string HeaderToggleLabel => IsHeaderCollapsed ? Resources.Strings.Hub_Header_Show : Resources.Strings.Hub_Header_Hide;

    /// <summary>The one-line strip shown while the header is hidden: "Extensions · Plugin".</summary>
    public string CompactHeaderText =>
        $"{Resources.Strings.Nav_Extensions} · {(IsPluginTab ? Resources.Strings.Nav_Plugin : Resources.Strings.Nav_Mode)}";

    public bool IsModeTab
    {
        get => SelectedTab == ExtensionsTab.Mode;
        set { if (value) SelectedTab = ExtensionsTab.Mode; }
    }

    public bool IsPluginTab
    {
        get => SelectedTab == ExtensionsTab.Plugin;
        set { if (value) SelectedTab = ExtensionsTab.Plugin; }
    }

    /// <summary>AmethystTool (Mode tab) has a newer release than the one installed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyUpdate))]
    [NotifyPropertyChangedFor(nameof(ModeTabLabel))]
    private bool _hasModeUpdate;

    /// <summary>The active plugin source has a newer build than the one installed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyUpdate))]
    [NotifyPropertyChangedFor(nameof(PluginTabLabel))]
    private bool _hasPluginUpdate;

    /// <summary>Drives the dot on the Extensions sidebar item.</summary>
    public bool HasAnyUpdate => HasModeUpdate || HasPluginUpdate;

    /// <summary>Accessible name / tooltip of the tabs: the dot is colour only, so the name says it too.</summary>
    public string ModeTabLabel => WithUpdate(Resources.Strings.Nav_Mode, HasModeUpdate);

    public string PluginTabLabel => WithUpdate(Resources.Strings.Nav_Plugin, HasPluginUpdate);

    internal static string WithUpdate(string label, bool hasUpdate) =>
        hasUpdate ? $"{label} · {Resources.Strings.Plugin_Badge_UpdateAvailable}" : label;

    /// <summary>Status checks finish on whatever thread awaited them (the Steam-open flow runs on the pool).
    /// Always queued, even from the UI thread, so reports apply in the order they were made: an inline "false"
    /// can never be overtaken by an older "true" still waiting in the queue.</summary>
    internal static void OnUi(Action action)
    {
        if (Application.Current?.Dispatcher is { } dispatcher) dispatcher.BeginInvoke(action);
        else action();
    }
}
