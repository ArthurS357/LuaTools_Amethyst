using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class AboutView : UserControl
{
    private const double TwoColumnThreshold = 680;
    private readonly AboutViewModel _viewModel;

    public AboutView(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateInfoColumns(ActualWidth);
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateInfoColumns(e.NewSize.Width);

    private void UpdateInfoColumns(double width)
    {
        if (width <= 0) return;
        InfoCardsGrid.Columns = width < TwoColumnThreshold ? 1 : 2;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (e.PropertyName == nameof(AboutViewModel.IsChangelogOpen) && _viewModel.IsChangelogOpen)
            Motion.AnimateEntrance(ChangelogList, fromY: 6, duration: Motion.ModeSwitchDuration);
    }
}
