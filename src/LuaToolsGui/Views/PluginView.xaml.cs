using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class PluginView : UserControl
{
    private readonly PluginViewModel _viewModel;

    public PluginView(PluginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!IsVisible) return;
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
        await _viewModel.LoadAsync();
    }

    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded || e.NewValue is not true) return;
        Motion.AnimateEntrance(ContentHost, fromY: 6, duration: Motion.ModeSwitchDuration);
        await _viewModel.LoadAsync();
    }
}
