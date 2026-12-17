using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using static LuaToolsGui.Views.VisualTreeHelpers;

namespace LuaToolsGui.Views;

public partial class BuildsView : UserControl, ISearchFocusable, IRefreshableView
{
    public void FocusSearch() =>
        ISearchFocusable.Focus(_viewModel.IsShowingDetail ? DetailPane.DepotSearchBox : SearchBox);
    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.RefreshCommand);

    private readonly BuildsViewModel _viewModel;

    public BuildsView(BuildsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // On a page change, jump the grid back to the top (the new page starts fresh).
        _viewModel.ScrollToTop = ScrollGridToTop;
        // Re-scan stplug-in each time the page is shown (lua files change as games are added/switched).
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnViewPreviewKeyDown;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // scan leaves the page empty and logged; the next visit scans again.
        try { await _viewModel.LoadAsync(); }
        catch (Exception ex) { AppLog.Log($"Depots: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (e.PropertyName == nameof(BuildsViewModel.IsShowingDetail))
        {
            if (_viewModel.IsShowingDetail)
                Motion.AnimateEntrance(DetailPane, fromX: 18, duration: Motion.ViewTransitionDuration);
            else
                Motion.AnimateEntrance(State1Host, fromX: -18, duration: Motion.ViewTransitionDuration);
        }
        else if (e.PropertyName == nameof(BuildsViewModel.ViewMode) && _viewModel.IsShowingGrid)
        {
            FrameworkElement target = _viewModel.IsListMode ? GameListView : GameGrid;
            Motion.AnimateEntrance(target, fromY: 8, duration: Motion.ModeSwitchDuration);
        }
    }

    private void OnViewPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        // The comparator sits over the detail: Esc closes it first, never the page behind it.
        if (_viewModel.Comparison.IsOpen)
        {
            e.Handled = true;
            _viewModel.Comparison.CloseCommand.Execute(null);
            return;
        }

        if (_viewModel.IsShowingDetail)
        {
            if (_viewModel.IsRemoving)
                return;

            if (_viewModel.IsDepotPickerOpen)
            {
                e.Handled = true;
                _viewModel.CancelDepotDownloadCommand.Execute(null);
                return;
            }
            if (_viewModel.IsRenaming)
            {
                e.Handled = true;
                _viewModel.CancelRenameCommand.Execute(null);
                return;
            }
            if (_viewModel.IsEditing)
            {
                e.Handled = true;
                _viewModel.CancelEditCommand.Execute(null);
                return;
            }

            if (ISearchFocusable.TryClearFocusedSearch(DetailPane.DepotSearchBox, e))
                return;

            e.Handled = true;
            _viewModel.BackToGridCommand.Execute(null);
            return;
        }

        ISearchFocusable.TryClearFocusedSearch(SearchBox, e);
    }

    /// <summary>Scroll the active grid or list back to offset 0 after page changes.</summary>
    private void ScrollGridToTop()
    {
        if (_viewModel.IsListMode)
        {
            GameListView.ScrollToTop();
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (FindDescendant<ScrollViewer>(GameGrid) is { } sv) sv.ScrollToTop();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // Both fire as a virtualized game card is realized/scrolled into view — resolve its cover.
    // EnsureResolvedAsync is idempotent (skips if a cover is already loaded), so double-firing is safe.
    private void GameRow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is LuaTileViewModel game) _viewModel.ResolveGame(game);
    }

    private void GameRow_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LuaTileViewModel game }) _viewModel.ResolveGame(game);
    }
}
