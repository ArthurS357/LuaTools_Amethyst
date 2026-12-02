using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Dark modal reference listing global and contextual keyboard shortcuts (F1 / shell button).</summary>
public partial class KeyboardShortcutsOverlay : UserControl
{
    public KeyboardShortcutsOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as MainViewModel)?.CloseKeyboardShortcutsCommand.Execute(null);
}
