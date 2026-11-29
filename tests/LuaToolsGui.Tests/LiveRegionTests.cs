using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AwesomeAssertions;
using LuaToolsGui.Themes;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// WPF treats AutomationProperties.LiveSetting as metadata only: a screen reader hears nothing until the app
/// raises LiveRegionChanged. LiveRegion does that once, app-wide, for every TextBlock that declares one.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class LiveRegionTests(ThemeHost host)
{
    private static Window Offscreen(UIElement content) => new()
    {
        Content = content,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
    };

    [Fact]
    public void A_live_TextBlock_announces_each_new_text_and_a_plain_one_stays_silent() => host.On(_ =>
    {
        LiveRegion.Register();
        var announced = new List<TextBlock>();
        var original = LiveRegion.Announce;
        LiveRegion.Announce = announced.Add;
        var live = new TextBlock();
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Polite);
        var quiet = new TextBlock();
        var window = Offscreen(new StackPanel { Children = { live, quiet } });
        try
        {
            window.Show();
            window.UpdateLayout();

            live.Text = "Saved";
            quiet.Text = "not live";
            announced.Should().Equal(live);

            live.Text = "";
            announced.Should().HaveCount(1, "clearing a status is not news");

            window.Content = null; // Unloaded: the hook must let go (singleton pages come and go)
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                static () => { }, System.Windows.Threading.DispatcherPriority.Background); // Unloaded is posted
            live.Text = "while away";
            announced.Should().HaveCount(1);
        }
        finally
        {
            window.Close();
            LiveRegion.Announce = original;
        }
    });

    [Fact]
    public void The_real_announcer_is_safe_with_no_screen_reader_listening() => host.On(_ =>
    {
        LiveRegion.Register();
        var live = new TextBlock();
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Assertive);
        var window = Offscreen(live);
        try
        {
            window.Show();
            window.UpdateLayout();
            var act = () => live.Text = "Invalid code";
            act.Should().NotThrow();
        }
        finally { window.Close(); }
    });
}
