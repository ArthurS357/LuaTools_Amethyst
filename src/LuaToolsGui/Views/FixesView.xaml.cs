using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using static LuaToolsGui.Views.VisualTreeHelpers;

namespace LuaToolsGui.Views;

public partial class FixesView : UserControl, ISearchFocusable, IRefreshableView
{
    public void FocusSearch() => ISearchFocusable.Focus(SearchBox);
    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.RefreshCommand);

    private readonly FixesViewModel _viewModel;

    public FixesView(FixesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // On a page change, jump the grid/list back to the top (the new page starts fresh).
        _viewModel.ScrollToTop = ScrollGridToTop;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded; // switching tabs must not leave a load or stale PropertyChanged subscription running
        PreviewKeyDown += OnViewPreviewKeyDown;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        // async void: an exception that escapes here goes to the Dispatcher and ends the process. A failed
        // load leaves the page as it was and logged; the next visit loads again.
        try { await _viewModel.LoadAsync(); }
        catch (Exception ex) { AppLog.Log($"Fixes: loading the page failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.CancelLoad();
        // A sidebar click is not blocked by the scrim: close the guide so it never comes back open without focus.
        _viewModel.CloseMakeFixGuideCommand.Execute(null);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (e.PropertyName == nameof(FixesViewModel.ViewMode))
        {
            FrameworkElement target = _viewModel.IsListMode ? GameListView : GameScroller;
            Motion.AnimateEntrance(target, fromY: 8, duration: Motion.ModeSwitchDuration);
        }
        else if (e.PropertyName == nameof(FixesViewModel.IsMakeFixOpen))
        {
            if (_viewModel.IsMakeFixOpen)
            {
                Motion.AnimateEntrance(MakeFixOverlay.Dialog, fromY: 12, duration: Motion.ViewTransitionDuration);
                // After the Visibility binding has shown it: a collapsed button cannot take focus.
                Dispatcher.BeginInvoke(() => MakeFixOverlay.CloseGuideButton.Focus(),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
            else if (MakeFixButton.IsVisible)
                MakeFixButton.Focus();
        }
        else if (e.PropertyName == nameof(FixesViewModel.IsDetailOpen) && _viewModel.IsDetailOpen)
        {
            Motion.AnimateEntrance(DetailFlyout.Panel, fromX: 24, duration: Motion.ViewTransitionDuration);
        }
        else if ((e.PropertyName == nameof(FixesViewModel.SelectedTagId)
               || e.PropertyName == nameof(FixesViewModel.MyGamesOnly))
              && _viewModel.ShowItems)
        {
            FrameworkElement target = _viewModel.IsListMode ? GameListView : GameScroller;
            Motion.AnimateEntrance(target, fromY: 6, duration: Motion.ModeSwitchDuration);
        }
    }

    private void OnViewPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;

        if (_viewModel.IsMakeFixOpen)
        {
            e.Handled = true;
            _viewModel.CloseMakeFixGuideCommand.Execute(null);
        }
        else if (_viewModel.IsConfirmingRevert)
        {
            e.Handled = true;
            _viewModel.CancelRevertConfirmCommand.Execute(null);
        }
        else if (_viewModel.IsDetailOpen)
        {
            e.Handled = true;
            _viewModel.CloseDetailCommand.Execute(null);
        }
        else
        {
            ISearchFocusable.TryClearFocusedSearch(SearchBox, e);
        }
    }

    /// <summary>
    /// The link text comes from a fix description served by lua.tools or the catalog, and
    /// <see cref="SteamService.OpenUrl"/> hands it to ShellExecute — so only an absolute http(s) address gets
    /// through (no <c>file:</c>, UNC, <c>ms-msdt:</c>, <c>steam:</c>, <c>javascript:</c>). OpenUrl itself stays
    /// as it is: other callers use it for folders and steam:// links.
    /// </summary>
    internal static bool TryGetWebUrl(string? url, out string absolute)
    {
        absolute = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        absolute = uri.AbsoluteUri;
        return true;
    }

    internal static void OpenWebUrl(string? url)
    {
        if (!TryGetWebUrl(url, out string absolute)) return;
        try { SteamService.OpenUrl(absolute); } catch { /* bad/blocked URL — ignore */ }
    }

    private void Tile_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is FixGameCardVm game) _viewModel.ResolveCover(game);
    }

    private void Tile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FixGameCardVm game }) _viewModel.ResolveCover(game);
    }

    /// <summary>Scroll the active game grid or list back to offset 0. Dispatched so it runs after the new
    /// page's items have been laid out (the ScrollViewer exists once the control is templated).</summary>
    private void ScrollGridToTop()
    {
        if (_viewModel.IsListMode)
        {
            GameListView.ScrollToTop();
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (FindDescendant<ScrollViewer>(GameScroller) is { } sv) sv.ScrollToTop();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
