using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Services;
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
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await _viewModel.LoadAsync(); }
        catch (Exception ex) { AppLog.Log($"Plugin: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded || e.NewValue is not true) return;
        Motion.AnimateEntrance(ContentHost, fromY: 6, duration: Motion.ModeSwitchDuration);
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await _viewModel.LoadAsync(); }
        catch (Exception ex) { AppLog.Log($"Plugin: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }
}
