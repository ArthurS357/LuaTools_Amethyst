using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _importPanelShown = _viewModel.ShowImportPanel;
        if (!IsVisible) return;
        _viewModel.SyncFastFetch();
        // Installed / in the offline vault badges: a fresh local snapshot each time the page appears.
        _ = _viewModel.RefreshOwnershipAsync();
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
    }

    /// <summary>The Games hub switched to this tab. Not tied to IsVisibleChanged, which a tray restore fires too.</summary>
    internal void ShowAsTab()
    {
        _viewModel.SyncFastFetch();
        _ = _viewModel.RefreshOwnershipAsync();
        Motion.AnimateEntrance(ContentHost, fromY: 6, duration: Motion.ModeSwitchDuration);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

    /// <summary>ShowImportPanel is re-raised on every keystroke: only a hidden → shown change animates.</summary>
    private bool _importPanelShown = true;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (e.PropertyName == nameof(DownloadViewModel.ShowImportPanel))
        {
            bool shown = _viewModel.ShowImportPanel;
            if (shown && !_importPanelShown)
                Motion.AnimateEntrance(ImportPanel, fromY: -8, duration: Motion.ModeSwitchDuration);
            _importPanelShown = shown;
        }
        else if (e.PropertyName == nameof(DownloadViewModel.HasDetails) && _viewModel.HasDetails)
            Motion.AnimateEntrance(DetailsCard, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.HasSources) && _viewModel.HasSources)
            Motion.AnimateEntrance(SourcesSectionHost.SourcesList, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.HasDlcInfo) && _viewModel.HasDlcInfo)
            Motion.AnimateEntrance(DlcSectionHost, fromY: 8, duration: Motion.ModeSwitchDuration);
        else if (e.PropertyName == nameof(DownloadViewModel.IsConfirmingOverwrite) && _viewModel.IsConfirmingOverwrite)
            Motion.AnimateEntrance(OverwriteOverlayHost, fromY: 0, duration: Motion.ModeSwitchDuration);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled) TryHandleKey(e);
    }

    internal void TryHandleKey(KeyEventArgs e)
    {
        if (e.Handled) return;

        if (ShouldPasteFiles(e.Key, Keyboard.Modifiers, e.IsRepeat, ClipboardHasFiles, IsModalOpen))
        {
            e.Handled = true;
            PasteFiles();
            return;
        }
        if (e.Key != Key.Escape) return;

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

    /// <summary>
    /// Ctrl+V pastes FILES (copied in Explorer or a Discord download folder) into the same install flow as a drop.
    /// Only with a file list on the clipboard: a text-only clipboard is never intercepted, so pasting into the
    /// search box (or any text field here) works as always. Never under a modal or the page's own overlays, and
    /// never on key repeat (holding Ctrl+V must not queue the same files again and again).
    /// </summary>
    /// <remarks>The clipboard and the overlay scan are callbacks, checked only once the keys match, so typing pays
    /// for neither; the clipboard (cheap) is asked before the visual-tree walk.</remarks>
    internal static bool ShouldPasteFiles(Key key, ModifierKeys modifiers, bool isRepeat,
        Func<bool> clipboardHasFiles, Func<bool> modalOpen) =>
        key == Key.V && modifiers == ModifierKeys.Control && !isRepeat && clipboardHasFiles() && !modalOpen();

    /// <summary>The pasted file list, handed to the drop flow exactly as a drop's paths would be.</summary>
    internal static Task ForwardPastedFilesAsync(DropInstallViewModel drop, StringCollection files) =>
        drop.HandleDropAsync([.. files.Cast<string>()]);

    /// <remarks>Some file managers put text next to the file list: inside a text field, the text wins.</remarks>
    private static bool ClipboardHasFiles()
    {
        try { return Clipboard.ContainsFileDropList() && !(Keyboard.FocusedElement is TextBoxBase && Clipboard.ContainsText()); }
        catch (ExternalException) { return false; } // clipboard held by another app: treat as "no files"
    }

    /// <summary>A dialog window, onboarding, the shortcuts guide, or any page confirm/flyout (the shell's own rule).</summary>
    private bool IsModalOpen() =>
        ComponentDispatcher.IsThreadModal
        || MainWindow.HasOpenOverlay(Window.GetWindow(this) ?? (DependencyObject)this,
            TryFindResource("ScrimBrush"), TryFindResource("ScrimSoftBrush"), TryFindResource("ScrimLightBrush"));

    // async void like DropZone.OnDrop: an input handler, and a failure surfaces through the app's dispatcher handler.
    private async void PasteFiles()
    {
        StringCollection files;
        try { files = Clipboard.GetFileDropList(); }
        catch (ExternalException) { return; } // the clipboard changed hands between the check and the read
        await ForwardPastedFilesAsync(_viewModel.Drop, files);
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

    // ── Strip paging (‹ › in each strip header; the scrollbar itself is hidden) ──

    private static readonly TimeSpan PageScrollDuration = TimeSpan.FromMilliseconds(240);

    /// <summary>Drives a strip's ScrollViewer from an animation (HorizontalOffset itself is read-only).</summary>
    private static readonly DependencyProperty AnimatedHorizontalOffsetProperty = DependencyProperty.RegisterAttached(
        "AnimatedHorizontalOffset", typeof(double), typeof(DownloadView),
        new PropertyMetadata(0d, static (d, e) => ((ScrollViewer)d).ScrollToHorizontalOffset((double)e.NewValue)));

    /// <summary>One viewport to the left (direction &lt; 0) or right, clamped to the strip.</summary>
    internal static double PageTarget(double offset, double viewportWidth, double scrollableWidth, int direction) =>
        Math.Clamp(offset + Math.Sign(direction) * Math.Max(viewportWidth, 0), 0, Math.Max(scrollableWidth, 0));

    private void FeaturedPrev_Click(object sender, RoutedEventArgs e) => PageStrip(sender, -1);

    private void FeaturedNext_Click(object sender, RoutedEventArgs e) => PageStrip(sender, +1);

    private static void PageStrip(object sender, int direction)
    {
        if ((sender as FrameworkElement)?.Tag is not DependencyObject list || FindDescendant<ScrollViewer>(list) is not { } sv)
            return;

        double target = PageTarget(sv.HorizontalOffset, sv.ViewportWidth, sv.ScrollableWidth, direction);
        if (!Motion.AreAnimationsEnabled)
        {
            sv.BeginAnimation(AnimatedHorizontalOffsetProperty, null);
            sv.ScrollToHorizontalOffset(target);
            return;
        }
        // HoldEnd on purpose: Stop (or clearing the clock) would fall back to the base value 0 and jump home.
        sv.BeginAnimation(AnimatedHorizontalOffsetProperty, new DoubleAnimation(sv.HorizontalOffset, target, PageScrollDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>‹ is off at the start of a strip, › at its end (and both when nothing overflows).</summary>
    private void FeaturedStrip_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer sv) return;
        var (prev, next) = ReferenceEquals(sender, TopSellersList)
            ? (TopSellersPrevButton, TopSellersNextButton)
            : (NewReleasesPrevButton, NewReleasesNextButton);
        bool canPrev = CanScrollHorizontally(sv.HorizontalOffset, sv.ScrollableWidth, +1);
        bool canNext = CanScrollHorizontally(sv.HorizontalOffset, sv.ScrollableWidth, -1);
        // Disabling the focused pager would drop keyboard focus: hand it to its sibling first.
        if (!canNext && next.IsKeyboardFocused && canPrev) prev.Focus();
        if (!canPrev && prev.IsKeyboardFocused && canNext) next.Focus();
        prev.IsEnabled = canPrev;
        next.IsEnabled = canNext;
    }

    // ── Search box adornments (mode chip + ×, inside the box) ──

    private Thickness? _searchBoxPadding;

    /// <summary>Keep typed text clear of the in-box chip and ×: the box's right padding follows their width.</summary>
    private void SearchAdornments_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var basePadding = _searchBoxPadding ??= SearchBox.Padding;
        SearchBox.Padding = new Thickness(basePadding.Left, basePadding.Top,
            basePadding.Right + SearchAdornments.ActualWidth + SearchAdornments.Margin.Right, basePadding.Bottom);
    }
}
