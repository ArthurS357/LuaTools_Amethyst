using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using static LuaToolsGui.Views.VisualTreeHelpers;

namespace LuaToolsGui.Views;

public partial class DownloadView : UserControl, ISearchFocusable
{
    public void FocusSearch() => ISearchFocusable.Focus(SearchBox);

    private readonly DownloadViewModel _viewModel;

    public DownloadView(DownloadViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // Warm the featured strips in the background (best-effort; no-op if already loaded).
        _ = viewModel.LoadFeaturedAsync();
        // Pull the latest FastFetch value each time the view appears (it's also toggleable in Settings).
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        // handledEventsToo: the row marks its own release handled, and a captured release never reaches a row.
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => _pressedItem = null), handledEventsToo: true);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.SyncFastFetch();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (e.PropertyName == nameof(DownloadViewModel.HasDetails) && _viewModel.HasDetails)
            Motion.AnimateEntrance(DetailsCard, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.HasSources) && _viewModel.HasSources)
            Motion.AnimateEntrance(SourcesList, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.HasDlcInfo) && _viewModel.HasDlcInfo)
            Motion.AnimateEntrance(DlcSectionHost, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.IsConfirmingOverwrite) && _viewModel.IsConfirmingOverwrite)
            Motion.AnimateEntrance(OverwriteOverlayHost, fromY: 0, duration: Motion.ModeSwitchDuration);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;

        if (_viewModel.IsConfirmingOverwrite)
        {
            _viewModel.CancelOverwriteCommand.Execute(null);
            e.Handled = true;
        }
        else if (_viewModel.Drop.IsConfirming)
        {
            _viewModel.Drop.CancelOverwriteCommand.Execute(null);
            e.Handled = true;
        }
        else if (_viewModel.IsResultsOpen)
        {
            _viewModel.CloseResultsCommand.Execute(null);
            e.Handled = true;
        }
        else
        {
            ISearchFocusable.TryClearFocusedSearch(SearchBox, e);
        }
    }

    // A fresh template root gets its DataContext before it is connected, so only Loaded sees the first
    // realization; a recycled container only raises DataContextChanged. The view-model ignores the second
    // trigger for the same item (SearchResultItem/FeaturedItem.CoverRequested).
    private void SearchRow_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SearchResultItem item })
            _viewModel.ResolveSearchCover(item);
    }

    private void SearchRow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is SearchResultItem item)
            _viewModel.ResolveSearchCover(item);
    }

    // A row/card "click" is a press AND a release on that same item: a release alone (pressed on the page
    // scrollbar or another row, then dragged over) must not load a game. Every press inside the page clears the
    // mark on its way down (tunnelling) and the pressed row sets it (bubbling); every release that reaches the
    // page clears it after the rows had their look (see the constructor), including one the ListBox captured.
    // The ITEM is remembered, not the element: a row recycled onto another item mid-press is not what was pressed.
    private object? _pressedItem;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressedItem = null;
        base.OnPreviewMouseLeftButtonDown(e);
    }

    private void Row_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _pressedItem = (sender as FrameworkElement)?.DataContext;

    private bool ReleasedWherePressed(object sender)
    {
        bool same = _pressedItem is not null && ReferenceEquals(_pressedItem, (sender as FrameworkElement)?.DataContext);
        _pressedItem = null;
        return same;
    }

    private void SearchRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (ReleasedWherePressed(sender) && sender is FrameworkElement { DataContext: SearchResultItem item })
        {
            e.Handled = true;
            _viewModel.SelectResultCommand.Execute(item);
        }
    }

    private void SearchResultsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Act ONLY when focus is directly on the ListBoxItem container so inner controls or SearchBox never collide.
        if (e.OriginalSource is not ListBoxItem { DataContext: SearchResultItem item })
            return;

        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            _viewModel.SelectResultCommand.Execute(item);
        }
    }

    private void FeaturedCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FeaturedItem item })
            _viewModel.ResolveFeaturedCover(item);
    }

    private void FeaturedCard_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is FeaturedItem item)
            _viewModel.ResolveFeaturedCover(item);
    }

    private void FeaturedCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (ReleasedWherePressed(sender) && sender is FrameworkElement { DataContext: FeaturedItem item })
        {
            e.Handled = true;
            _viewModel.SelectFeaturedCommand.Execute(item);
        }
    }

    private void FeaturedStrip_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not ListBoxItem { DataContext: FeaturedItem item })
            return;

        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            _viewModel.SelectFeaturedCommand.Execute(item);
        }
    }

    /// <summary>The featured strips scroll horizontally inside the ListBox's internal ScrollViewer; translate
    /// vertical wheel deltas to horizontal offsets only while the strip can still move that way. At either
    /// edge (or with nothing overflowing) the event stays unhandled, and the strip's passive ScrollViewer
    /// lets it bubble so the page keeps scrolling under the cursor.</summary>
    private void FeaturedStrip_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject host) return;
        var sv = FindDescendant<ScrollViewer>(host);
        if (sv is null || !CanScrollHorizontally(sv.HorizontalOffset, sv.ScrollableWidth, e.Delta)) return;

        sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>Wheel up (delta &gt; 0) scrolls left, so it needs room on the left; wheel down needs room on the right.</summary>
    internal static bool CanScrollHorizontally(double offset, double scrollableWidth, int delta) =>
        delta > 0 ? offset > 0 : delta < 0 && offset < scrollableWidth;
}
