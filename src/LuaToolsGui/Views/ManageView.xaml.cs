using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using static LuaToolsGui.Views.VisualTreeHelpers;

namespace LuaToolsGui.Views;

public partial class ManageView : UserControl, ISearchFocusable, IRefreshableView
{
    public void FocusSearch() => ISearchFocusable.Focus(SearchBox);
    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.RefreshCommand);

    private readonly ManageViewModel _viewModel;

    public ManageView(ManageViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // On a page change, jump the grid back to the top (the new page starts fresh).
        _viewModel.ScrollToTop = ScrollGridToTop;
        // Re-scan stplug-in each time the page is shown (lua files change as games are added).
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += (_, e) => TryHandleEscape(e);
    }

    internal void TryHandleEscape(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Handled || e.Key != System.Windows.Input.Key.Escape)
            return;

        if (_viewModel.IsDetailOpen)
        {
            if (!_viewModel.IsRemoving)
            {
                e.Handled = true;
                _viewModel.CloseDetailCommand.Execute(null);
            }
            return;
        }

        ISearchFocusable.TryClearFocusedSearch(SearchBox, e);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        if (!IsVisible) return;
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await ShowAsTabAsync(); }
        catch (Exception ex) { AppLog.Log($"Manage: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>The Games hub switched to this tab (or loaded on it). Not tied to IsVisibleChanged: a window
    /// restored from the tray turns visible again too, and a re-scan there would drop the selection and page.
    /// Joins a running scan without asking for another pass: showing the page changes no lua file.</summary>
    internal Task ShowAsTabAsync() => _viewModel.LoadAsync(rescanIfRunning: false);

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ManageViewModel.ViewMode) && IsLoaded)
        {
            FrameworkElement target = _viewModel.IsListMode ? GameListView : TileScroller;
            Motion.AnimateEntrance(target, fromY: 8, duration: Motion.ModeSwitchDuration);
        }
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
            if (FindDescendant<ScrollViewer>(TileScroller) is { } sv) sv.ScrollToTop();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // Both fire as a virtualized tile is realized/scrolled into view — resolve its cover.
    // EnsureResolvedAsync is idempotent (skips if a cover is already loaded), so double-firing is safe.
    private void Tile_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is LuaTileViewModel tile) _viewModel.ResolveTile(tile);
    }

    private void Tile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LuaTileViewModel tile }) _viewModel.ResolveTile(tile);
    }

    // Click (or Enter/Space on) a tile → toggle selection while in selection mode, otherwise open the detail flyout.
    // Select/Remove are siblings of the tile Button, so their clicks never reach here.
    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LuaTileViewModel tile }) return;

        if (_viewModel.IsSelecting) tile.IsSelected = !tile.IsSelected;
        else _viewModel.OpenDetailCommand.Execute(tile);
    }

    private void ToggleSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LuaTileViewModel tile })
            tile.IsSelected = !tile.IsSelected;
    }
}
