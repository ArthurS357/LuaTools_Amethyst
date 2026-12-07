using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class ExtensionsView : UserControl, IRefreshableView
{
    private readonly ExtensionsViewModel _viewModel;
    private readonly ModeView _modeView;
    private readonly PluginView _pluginView;

    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.IsModeTab
        ? (_modeView.DataContext as ModeViewModel)?.CheckForUpdatesCommand
        : (_pluginView.DataContext as PluginViewModel)?.CheckForUpdatesCommand);

    public ExtensionsView(ExtensionsViewModel viewModel, ModeView modeView, PluginView pluginView)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _modeView = modeView;
        _pluginView = pluginView;
        ModeHost.Child = modeView;
        PluginHost.Child = pluginView;
        // Tab switches need no handler here: each subview animates and loads itself on IsVisibleChanged.
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
}
