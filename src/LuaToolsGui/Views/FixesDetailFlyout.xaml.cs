using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Per-game fix release flyout split out of <see cref="FixesView"/>.</summary>
public partial class FixesDetailFlyout : UserControl
{
    public FixesDetailFlyout()
    {
        InitializeComponent();

        // Markdig.Wpf wires each link's Click to this command (parameter = the URL). Open it in the
        // system browser after http(s) validation, while suppressing WPF's in-app frame navigation.
        CommandBindings.Add(new CommandBinding(Markdig.Wpf.Commands.Hyperlink, OpenHyperlink));
        AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler((_, e) => e.Handled = true));
    }

    internal Border Panel => FlyoutPanel;

    private static void OpenHyperlink(object sender, ExecutedRoutedEventArgs e)
    {
        FixesView.OpenWebUrl(e.Parameter as string);
        e.Handled = true;
    }

    // MarkdownViewer hosts its own (non-scrolling) FlowDocumentScrollViewer that swallows the mouse
    // wheel, so the flyout's outer ScrollViewer never sees it. Re-raise the wheel event up the tree
    // so the parent scrolls when the pointer is over the markdown text.
    private void Markdown_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not UIElement el) return;
        e.Handled = true;
        el.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = sender,
        });
    }

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as FixesViewModel)?.CloseDetailCommand.Execute(null);

    private void Close_Click(object sender, RoutedEventArgs e) =>
        (DataContext as FixesViewModel)?.CloseDetailCommand.Execute(null);
}
