using System.Windows.Controls;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class PluginView : UserControl
{
    public PluginView(PluginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) =>
        {
            Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
            await viewModel.LoadAsync();
        };
    }
}
