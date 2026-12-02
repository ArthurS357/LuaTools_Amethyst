using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Modal educational guide overlay explaining how to build, validate, and submit an online fix.</summary>
public partial class FixesMakeFixOverlay : UserControl
{
    public FixesMakeFixOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as FixesViewModel)?.CloseMakeFixGuideCommand.Execute(null);
}
