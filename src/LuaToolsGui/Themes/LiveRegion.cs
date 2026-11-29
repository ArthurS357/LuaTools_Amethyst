using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace LuaToolsGui.Themes;

/// <summary>
/// WPF treats <see cref="AutomationProperties.LiveSettingProperty"/> as metadata only: Narrator and NVDA hear
/// nothing until the app raises <see cref="AutomationEvents.LiveRegionChanged"/>. One class-level hook does it
/// for every TextBlock that declares a LiveSetting, so status and error lines across the pages are actually
/// announced without a per-element attribute.
/// </summary>
internal static class LiveRegion
{
    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private static bool _registered;

    /// <summary>Test seam: what "announce" means. A no-op inside UIA when no screen reader listens.</summary>
    internal static Action<TextBlock> Announce { get; set; } = static tb =>
        (UIElementAutomationPeer.FromElement(tb) ?? UIElementAutomationPeer.CreatePeerForElement(tb))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    /// <summary>Once, on the UI thread, before the first window. Idempotent.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        // A class handler for Loaded never runs on a plain TextBlock (WPF only broadcasts Loaded to elements
        // with an instance handler), so the hook starts where the LiveSetting is set, XAML included.
        AutomationProperties.LiveSettingProperty.OverrideMetadata(
            typeof(TextBlock), new FrameworkPropertyMetadata(AutomationLiveSetting.Off, OnLiveSettingChanged));
    }

    private static void OnLiveSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Loaded -= OnLoaded;
        tb.Unloaded -= OnUnloaded;
        TextDescriptor.RemoveValueChanged(tb, OnTextChanged);
        if ((AutomationLiveSetting)e.NewValue == AutomationLiveSetting.Off) return;
        tb.Loaded += OnLoaded;
        tb.Unloaded += OnUnloaded;
        if (tb.IsLoaded) TextDescriptor.AddValueChanged(tb, OnTextChanged);
    }

    // Pages are singletons that leave and rejoin the tree, so the text hook follows Loaded/Unloaded: the
    // descriptor holds the element strongly while hooked, and Unloaded lets it go.
    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var tb = (TextBlock)sender;
        TextDescriptor.RemoveValueChanged(tb, OnTextChanged);
        TextDescriptor.AddValueChanged(tb, OnTextChanged);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e) =>
        TextDescriptor.RemoveValueChanged((TextBlock)sender, OnTextChanged);

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock tb && !string.IsNullOrEmpty(tb.Text)) Announce(tb);
    }
}
