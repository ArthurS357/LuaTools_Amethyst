using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class GamesHubView : UserControl, ISearchFocusable, IRefreshableView
{
    private readonly GamesHubViewModel _viewModel;
    private readonly DownloadView _downloadView;
    private readonly DownloadsView _downloadsView;
    private readonly ManageView _manageView;
    private readonly VaultView _vaultView;

    /// <summary><paramref name="vaultView"/> is optional so isolated hub tests need no vault; the app always passes one.</summary>
    public GamesHubView(
        GamesHubViewModel viewModel,
        DownloadView downloadView,
        DownloadsView downloadsView,
        ManageView manageView,
        VaultView? vaultView = null)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _downloadView = downloadView;
        _downloadsView = downloadsView;
        _manageView = manageView;
        AddHost.Child = downloadView;
        DownloadsHost.Child = downloadsView;
        ManageHost.Child = manageView;
        _vaultView = vaultView ?? new VaultView(new VaultBrowserViewModel());
        VaultHost.Child = _vaultView;
        Loaded += OnLoaded;
        // Hub and view model are both singletons, so this subscription lives as long as the app.
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    // A tab switch refreshes the tab it opens. The first show goes through each subview's own Loaded instead
    // (it skips while hidden), and a tray restore triggers neither, so the library keeps its selection and page.
    private async void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GamesHubViewModel.SelectedTab) || !IsLoaded) return;
        switch (_viewModel.SelectedTab)
        {
            case GamesTab.Add:
                _downloadView.ShowAsTab();
                break;
            case GamesTab.Manage:
                await _manageView.ShowAsTabAsync();
                break;
            case GamesTab.Vault:
                await _vaultView.ShowAsTabAsync();
                break;
        }
    }

    public void FocusSearch()
    {
        if (_viewModel.IsManageTab)
        {
            _manageView.FocusSearch();
            return;
        }

        if (_viewModel.IsVaultTab)
        {
            _vaultView.FocusSearch();
            return;
        }

        if (_viewModel.IsDownloadsTab)
            _viewModel.SelectedTab = GamesTab.Add;

        _downloadView.FocusSearch();
    }

    public bool TryRefresh() => _viewModel.SelectedTab switch
    {
        GamesTab.Downloads => _downloadsView.TryRefresh(),
        GamesTab.Manage => _manageView.TryRefresh(),
        GamesTab.Vault => _vaultView.TryRefresh(),
        _ => false,
    };

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;

        // Forward hub-level Esc/Ctrl+V when focus is on the segmented tabs rather than inside the active subview.
        if (_viewModel.IsAddTab && !_downloadView.IsKeyboardFocusWithin)
            _downloadView.TryHandleKey(e);
        else if (_viewModel.IsManageTab && !_manageView.IsKeyboardFocusWithin)
            _manageView.TryHandleEscape(e);
        else if (_viewModel.IsVaultTab && !_vaultView.IsKeyboardFocusWithin)
            _vaultView.TryHandleEscape(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
}
