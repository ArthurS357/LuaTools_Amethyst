using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using AwesomeAssertions;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>The one tree walker every list view shares (it replaced seven private copies).</summary>
[Collection(ThemeHostCollection.Name)]
public sealed class VisualTreeHelpersTests(ThemeHost host)
{
    [Fact]
    public void FindDescendant_returns_the_first_match_depth_first_and_never_the_root() => host.On(_ =>
    {
        var inner = new Border();
        var outer = new Border { Child = new StackPanel { Children = { new Grid { Children = { inner } } } } };
        outer.Measure(new Size(100, 100));

        VisualTreeHelpers.FindDescendant<Grid>(outer).Should().NotBeNull();
        VisualTreeHelpers.FindDescendant<Border>(outer).Should().BeSameAs(inner, "the root itself is not a descendant");
        VisualTreeHelpers.FindDescendant<ScrollViewer>(outer).Should().BeNull();
    });

    [Fact]
    public void FindDescendant_reaches_into_templates_once_applied() => host.On(_ =>
    {
        var list = new ListBox { ItemsSource = new[] { "a" } };
        var window = new Window { Content = list, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            VisualTreeHelpers.FindDescendant<ScrollViewer>(list).Should().NotBeNull();
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Null_or_empty_inputs_return_null() => host.On(_ =>
    {
        VisualTreeHelpers.FindDescendant<Grid>(null).Should().BeNull();
        VisualTreeHelpers.FindDescendant<Grid>(new Border()).Should().BeNull();
        VisualTreeHelpers.FindAncestor<Grid>(null).Should().BeNull();
    });

    [Fact]
    public void FindAncestor_includes_the_start_and_walks_visual_parents() => host.On(_ =>
    {
        var button = new Button();
        var grid = new Grid { Children = { button } };

        VisualTreeHelpers.FindAncestor<Button>(button).Should().BeSameAs(button);
        VisualTreeHelpers.FindAncestor<Grid>(button).Should().BeSameAs(grid);
        VisualTreeHelpers.FindAncestor<ListBox>(button).Should().BeNull();
    });

    [Fact]
    public void FindAncestor_from_a_ContentElement_climbs_the_logical_tree_instead_of_throwing() => host.On(_ =>
    {
        // A click on text lands on a Run (a ContentElement): VisualTreeHelper.GetParent throws on it, which is
        // what ManageView's old visual-only copy did.
        var run = new Run("text");
        var button = new Button { Content = new TextBlock(run) };
        var window = new Window { Content = button, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            VisualTreeHelpers.FindAncestor<Button>(run).Should().BeSameAs(button);
        }
        finally { window.Close(); }
    });
}
