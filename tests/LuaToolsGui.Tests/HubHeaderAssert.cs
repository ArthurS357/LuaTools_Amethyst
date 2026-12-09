using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Themes;

namespace LuaToolsGui.Tests;

/// <summary>
/// The hideable hub header (Games and Extensions, 1.10.8), checked the same way on both hubs: the toggle hides the
/// title, subtitle and tab bar, leaves a one-line "Hub · Tab" strip, gives the height back to the active sub-panel,
/// keeps its own place (and so keyboard focus), names itself by what a click does, and stays readable on every palette.
/// </summary>
internal static class HubHeaderAssert
{
    /// <summary>The header band must free at least this much height for the sub-panel at 760 x 560.</summary>
    private const double MinHeightGained = 80;

    public static void TogglesAndGivesBackHeight(UserControl hub, string contentHostName, string expectedCompactText, Action pump)
    {
        var title = (FrameworkElement)hub.FindName("HubTitle");
        var tabBar = (FrameworkElement)hub.FindName("TabBar");
        var band = (FrameworkElement)hub.FindName("ContentHost");
        var compact = (TextBlock)hub.FindName("CompactHeaderText");
        var toggle = (Wpf.Ui.Controls.Button)hub.FindName("HeaderToggleButton");
        var content = (FrameworkElement)((FrameworkElement)hub.FindName(contentHostName)).Parent;

        title.IsVisible.Should().BeTrue("the header starts expanded");
        tabBar.IsVisible.Should().BeTrue();
        compact.IsVisible.Should().BeFalse();
        toggle.IsVisible.Should().BeTrue();
        toggle.Focusable.Should().BeTrue("the toggle is reachable with Tab");
        System.Windows.Input.KeyboardNavigation.GetIsTabStop(toggle).Should().BeTrue();
        AutomationProperties.GetName(toggle).Should().Be(Strings.Hub_Header_Hide);
        toggle.ToolTip.Should().Be(Strings.Hub_Header_Hide);
        toggle.TranslatePoint(new Point(0, 0), hub).X.Should().BeGreaterThan(title.TranslatePoint(new Point(0, 0), hub).X,
            "the toggle sits at the right of the header");
        double expandedContent = content.ActualHeight;

        toggle.Command.Execute(null);
        pump();

        title.IsVisible.Should().BeFalse("hidden: no title or subtitle");
        tabBar.IsVisible.Should().BeFalse("hidden: no tab bar");
        compact.IsVisible.Should().BeTrue();
        compact.Text.Should().Be(expectedCompactText);
        toggle.IsVisible.Should().BeTrue("the same button shows the header again in one click");
        AutomationProperties.GetName(toggle).Should().Be(Strings.Hub_Header_Show);
        toggle.ToolTip.Should().Be(Strings.Hub_Header_Show);
        band.ActualHeight.Should().BeLessThanOrEqualTo(Math.Max(compact.ActualHeight, toggle.ActualHeight) + 0.5,
            "the hidden header is a single line");
        (content.ActualHeight - expandedContent).Should().BeGreaterThanOrEqualTo(MinHeightGained,
            "hiding the header gives its height to the sub-panel");

        foreach (var palette in AccentPalette.All)
        {
            LuaToolsGui.App.ApplyAccentPalette(palette);
            pump();
            var surface = ((SolidColorBrush)Application.Current.TryFindResource("SurfaceBaseBrush")).Color;
            Wcag.Contrast(((SolidColorBrush)compact.Foreground).Color, surface)
                .Should().BeGreaterThanOrEqualTo(4.5, $"compact header text on {palette.Id}");
            var glyph = ((Panel)toggle.Content).Children.OfType<Wpf.Ui.Controls.SymbolIcon>().Single(i => i.IsVisible);
            glyph.Symbol.Should().Be(Wpf.Ui.Controls.SymbolRegular.ChevronDown24);
            Wcag.Contrast(((SolidColorBrush)glyph.Foreground).Color, surface)
                .Should().BeGreaterThanOrEqualTo(4.5, $"toggle glyph on {palette.Id}");
        }
        LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);

        toggle.Command.Execute(null);
        pump();

        title.IsVisible.Should().BeTrue();
        tabBar.IsVisible.Should().BeTrue();
        compact.IsVisible.Should().BeFalse();
        AutomationProperties.GetName(toggle).Should().Be(Strings.Hub_Header_Hide);
        content.ActualHeight.Should().BeApproximately(expandedContent, 0.5, "showing the header again restores the layout");
    }
}
