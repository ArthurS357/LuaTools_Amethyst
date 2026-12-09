using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Ctrl+P palette. Focus stays in the search box; the list follows the arrows. Esc is the shell's (MainWindow).</summary>
public partial class CommandPaletteOverlay : UserControl
{
    public CommandPaletteOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private CommandPaletteViewModel? Vm => DataContext as CommandPaletteViewModel;

    internal void Palette_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case Key.Down:
                vm.MoveSelection(1);
                break;
            case Key.Up:
                vm.MoveSelection(-1);
                break;
            case Key.Enter:
                vm.RunSelected();
                break;
            default:
                return;
        }
        if (vm.Selected is { } selected) PaletteList.ScrollIntoView(selected);
        e.Handled = true;
    }

    private void List_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (VisualTreeHelpers.FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null)
            return;
        Vm?.RunSelected();
    }

    private void Scrim_Click(object sender, MouseButtonEventArgs e) => Vm?.Close();
}
