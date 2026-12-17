using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class ModeView : UserControl
{
    private readonly ModeViewModel _viewModel;

    public ModeView(ModeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        if (!IsVisible) return;
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await _viewModel.LoadPageAsync(); }
        catch (Exception ex) { AppLog.Log($"Mode: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded || e.NewValue is not true) return;
        Motion.AnimateEntrance(ContentHost, fromY: 6, duration: Motion.ModeSwitchDuration);
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await _viewModel.LoadPageAsync(); }
        catch (Exception ex) { AppLog.Log($"Mode: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (e.PropertyName == nameof(ModeViewModel.IsConfirming) && _viewModel.IsConfirming)
            Motion.AnimateEntrance(ConfirmOverlayHost, fromY: 0, duration: Motion.ModeSwitchDuration);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;

        if (_viewModel.IsConfirming)
        {
            _viewModel.CancelConfirmCommand.Execute(null);
            e.Handled = true;
        }
    }
}
