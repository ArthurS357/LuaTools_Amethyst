using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// What a screen reader is told for each row. Without a name on the item container WPF announces the item's
/// <c>ToString()</c>, which here is the view-model's class name. Read from the automation tree of the compiled
/// view, so a mistyped binding path (silent in WPF) fails too.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public class ScreenReaderListNamesTests(ThemeHost host)
{
    private const string Game = "Counter-Strike 2";

    private static object Row(string list, string name) => list switch
    {
        "ManageListView" or "BuildsListView" => new LuaTileViewModel(730, @"C:\x\730.lua", DateTime.UnixEpoch, name, false),
        "FixesListView" => new FixGameCardVm(new DenuvoGameListing { AppId = "730", Name = name }),
        "SaveBackupDialog" => new SaveBackupRow(new SaveBackupEntry(name, @"C:\x", DateTime.UnixEpoch, 1)),
        "LaunchOptionsDialog" => new LaunchEntryViewModel(new LaunchOption { Description = name }),
        "QueueList" => new DownloadItem(new DownloadJob(default, "k", 730, name, "", null, null!, null!)),
        "HistoryList" => new DownloadHistoryEntry(new DownloadHistoryRecord("1", "manifest", 730, name, "", 0, "Completed", null, 0)),
        "LaunchOverridesDialog" => new LaunchOverrideRow(730, name, "game.exe -novid"),
        "AddDlcSection" => new DlcDepot { DepotId = name }, // a depot row has no name: its id is what it shows
        _ => throw new ArgumentOutOfRangeException(nameof(list), list, null),
    };

    private static IEnumerable<DependencyObject> Tree(DependencyObject node) =>
        LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Tree).Prepend(node);

    /// <summary>Load the view, give its list these rows and return what UI Automation reports for them.</summary>
    private static (ListBox List, string[] Names) Announce(string list, params object[] rows)
    {
        bool download = list is "QueueList" or "HistoryList";
        var view = CompiledBaml.LoadView($"Views/{(download ? "DownloadsView" : list)}.xaml");
        var box = Tree(view).OfType<ListBox>().Single(b => !download || b.Name == list);

        box.ItemsSource = rows;
        box.Measure(new Size(600, 600));
        box.Arrange(new Rect(0, 0, 600, 600));
        box.UpdateLayout();
        var peers = UIElementAutomationPeer.CreatePeerForElement(box).GetChildren();
        return (box, peers.Select(p => p.GetName()).ToArray());
    }

    [Theory]
    [InlineData("ManageListView")]
    [InlineData("BuildsListView")]
    [InlineData("FixesListView")]
    [InlineData("SaveBackupDialog")]
    [InlineData("LaunchOptionsDialog")]
    [InlineData("QueueList")]
    [InlineData("HistoryList")]
    [InlineData("LaunchOverridesDialog")]
    [InlineData("AddDlcSection")]
    public void Each_row_is_announced_by_its_game_name_and_keeps_the_shared_row_style(string list)
    {
        host.On(app =>
        {
            var (box, names) = Announce(list, Row(list, Game));

            names.Should().Equal(Game);

            var shared = (Style)app.FindResource("ListItemStyle");
            box.ItemContainerStyle.BasedOn.Should().BeSameAs(shared, "the row keeps WPF-UI's template and states");
            var row = (ListBoxItem)box.ItemContainerGenerator.ContainerFromIndex(0);
            row.FocusVisualStyle.Should().BeSameAs(app.FindResource("DefaultControlFocusVisualStyle"));
            row.Focusable.Should().Be(list != "SaveBackupDialog", "backup rows are not tab stops: their buttons are");
        });
    }

    [Theory]
    [InlineData("ManageListView")]
    [InlineData("BuildsListView")]
    [InlineData("FixesListView")]
    [InlineData("SaveBackupDialog")]
    [InlineData("LaunchOptionsDialog")]
    [InlineData("QueueList")]
    [InlineData("HistoryList")]
    [InlineData("LaunchOverridesDialog")]
    [InlineData("AddDlcSection")]
    public void An_empty_name_does_not_break_the_row(string list) =>
        host.On(_ => Announce(list, Row(list, "")).Names.Should().HaveCount(1));

    [Fact]
    public void A_launch_entry_just_added_is_announced_by_what_its_row_shows()
    {
        // "Add entry" starts with no description and no executable: the title is blank, the subtitle is the OS.
        var blank = new LaunchEntryViewModel(new LaunchOption { OsList = "windows" });

        host.On(_ => Announce("LaunchOptionsDialog", blank).Names.Should().Equal("windows"));
    }
    [Fact]
    public void The_active_build_picker_reads_the_build_label() =>
        new VariantRowViewModel(new LuaVariant("h", LuaVariantKind.Default, null, "My build",
            DateTime.UnixEpoch, null, new Dictionary<string, string>(), 0, 0))
            .ToString().Should().Be("My build");

    // The stored values are English keys; the row shows a translation and so must the screen reader.
    [Theory]
    [InlineData("ManageView", 7)]
    [InlineData("BuildsView", 2)]
    [InlineData("FixesView", 2)]
    public void A_filter_dropdown_names_its_items_in_the_ui_language_not_by_their_stored_key(string page, int dropdowns)
    {
        host.On(app =>
        {
            var view = CompiledBaml.LoadView($"Views/{page}.xaml");
            var boxes = Tree(view).OfType<ComboBox>()
                .Where(b => b.ItemTemplate == view.Resources["FilterOptionTemplate"]).ToList();

            boxes.Should().HaveCount(dropdowns);
            foreach (var style in boxes.Select(b => b.ItemContainerStyle))
            {
                style.Should().NotBeNull();
                style.BasedOn.Should().BeSameAs(app.FindResource(typeof(ComboBoxItem)),
                    "the item keeps WPF-UI's template and states");
                // "Hide adult" reads differently in every language, English included.
                AutomationProperties.GetName(new ComboBoxItem { DataContext = "Hide adult", Style = style })
                    .Should().Be(Strings.Manage_Content_HideAdult);
                AutomationProperties.GetName(new ComboBoxItem { DataContext = "Any", Style = style })
                    .Should().Be(Strings.Manage_Opt_Any);
            }
        });
    }
}
