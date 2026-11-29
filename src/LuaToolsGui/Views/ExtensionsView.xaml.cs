using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class ExtensionsView : UserControl
{
    public ExtensionsView(ExtensionsViewModel viewModel, ModeView modeView, PluginView pluginView)
    {
        InitializeComponent();
        DataContext = viewModel;
        ModeHost.Child = modeView;
        PluginHost.Child = pluginView;
        // Tab switches need no handler here: each subview animates and loads itself on IsVisibleChanged.
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
}
