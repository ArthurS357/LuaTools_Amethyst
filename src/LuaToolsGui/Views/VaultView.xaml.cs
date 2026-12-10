using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class VaultView : UserControl, ISearchFocusable, IRefreshableView
{
    private readonly VaultBrowserViewModel _viewModel;

    public VaultView(VaultBrowserViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        PreviewKeyDown += (_, e) => TryHandleEscape(e);
        // First show (Ctrl+P or a deep link selects Vault before the hub is loaded) and every return to Games:
        // the hub's tab-switch refresh skips while it is not loaded. Same pattern as ManageView.OnLoaded.
        Loaded += async (_, _) => { if (IsVisible) await _viewModel.LoadAsync(); };
    }

    public void FocusSearch() => ISearchFocusable.Focus(SearchBox);

    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.LoadCommand);

    /// <summary>The Games hub switched to this tab: re-read the vault (a backup or install may have changed it).</summary>
    internal Task ShowAsTabAsync() => _viewModel.LoadAsync();

    internal void TryHandleEscape(KeyEventArgs e) => ISearchFocusable.TryClearFocusedSearch(SearchBox, e);
}
