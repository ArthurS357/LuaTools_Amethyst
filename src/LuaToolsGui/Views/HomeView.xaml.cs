using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class HomeView : UserControl, IRefreshableView
{
    private readonly HomeViewModel _viewModel;

    public bool TryRefresh() => IRefreshableView.TryExecute(_viewModel.RefreshStatusCommand);

    public HomeView(HomeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += async (_, _) =>
        {
            Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
            await _viewModel.LoadAsync();
        };
    }

    // Esc dismisses the drop-install overwrite confirm (same as the Add page), never the page itself.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || !_viewModel.Drop.IsConfirming) return;

        _viewModel.Drop.CancelOverwriteCommand.Execute(null);
        e.Handled = true;
    }
}
