using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Depots comparator modal (active lua vs a preset or the vault copy). Takes focus when shown so
/// Esc and Tab stay inside it; BuildsView routes Esc here before leaving the detail.</summary>
public partial class BuildsCompareOverlay : UserControl
{
    public BuildsCompareOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as LuaCompareViewModel)?.CloseCommand.Execute(null);
}
