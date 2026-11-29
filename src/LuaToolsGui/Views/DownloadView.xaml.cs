using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class DownloadView : UserControl
{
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
        else if (_viewModel.IsResultsOpen)
        {
            _viewModel.CloseResultsCommand.Execute(null);
            e.Handled = true;
        }
    }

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

    private void SearchRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SearchResultItem item })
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
        if (sender is FrameworkElement { DataContext: FeaturedItem item })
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

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }
}
