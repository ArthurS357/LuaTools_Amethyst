using CommunityToolkit.Mvvm.ComponentModel;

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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeTab))]
    [NotifyPropertyChangedFor(nameof(IsPluginTab))]
    private ExtensionsTab _selectedTab = ExtensionsTab.Mode;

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
}
