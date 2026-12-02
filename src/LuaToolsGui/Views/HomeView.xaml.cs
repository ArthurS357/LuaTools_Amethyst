using System.Windows.Controls;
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
}
