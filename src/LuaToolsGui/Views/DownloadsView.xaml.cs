using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class DownloadsView : UserControl, IRefreshableView
{
    private readonly DownloadsViewModel _viewModel;

    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.RefreshCommand);

    public DownloadsView(DownloadsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        ListsHost.SizeChanged += (_, _) => UpdateQueueCap();
    }

    private const double QueueCapMax = 360;

    /// <summary>
    /// Cap the queue while history shares the page. It has to live on QueueHost: a Grid measures an Auto row
    /// with infinite height (RowDefinition.MaxHeight is ignored there), which realized every row and clipped
    /// the list. Half the lists' height keeps history usable at the window's 560 px minimum.
    /// </summary>
    private void UpdateQueueCap() =>
        QueueHost.MaxHeight = !_viewModel.HasHistory
            ? double.PositiveInfinity
            : ListsHost.ActualHeight > 0 ? Math.Min(QueueCapMax, ListsHost.ActualHeight / 2) : QueueCapMax;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        if (!IsVisible) return;
        UpdateQueueCap();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded || e.NewValue is not true) return;
        UpdateQueueCap();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (e.PropertyName == nameof(DownloadsViewModel.HasHistory)) UpdateQueueCap();

        if (e.PropertyName == nameof(DownloadsViewModel.HasItems) && _viewModel.HasItems)
            Motion.AnimateEntrance(QueueList, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadsViewModel.HasHistory) && _viewModel.HasHistory)
            Motion.AnimateEntrance(HistorySection, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadsViewModel.IsEmpty) && _viewModel.IsEmpty)
            Motion.AnimateEntrance(EmptyStateHost, fromY: 8, duration: Motion.ViewTransitionDuration);
    }

    private void QueueRow_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DownloadItem item })
            _viewModel.ResolveCover(item);
    }

    private void QueueRow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is DownloadItem item)
            _viewModel.ResolveCover(item);
    }

    private void QueueList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not ListBoxItem { DataContext: DownloadItem item })
            return;

        if (e.Key == Key.Space)
        {
            if (item.CanPause)
            {
                e.Handled = true;
                _viewModel.PauseCommand.Execute(item);
            }
            else if (item.CanResume)
            {
                e.Handled = true;
                _viewModel.ResumeCommand.Execute(item);
            }
        }
        else if (e.Key == Key.Delete && item.CanRemove)
        {
            e.Handled = true;
            _viewModel.RemoveCommand.Execute(item);
        }
    }

    private void HistoryList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && e.OriginalSource is ListBoxItem { DataContext: DownloadHistoryEntry entry })
        {
            e.Handled = true;
            _viewModel.RemoveHistoryEntryCommand.Execute(entry);
        }
    }
}
