using System.Windows.Controls;
using System.Windows.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Activity Center modal: recent timeline from the app log and the sanitized diagnostic export.</summary>
public partial class ActivityCenterOverlay : UserControl
{
    public ActivityCenterOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as ActivityCenterViewModel)?.CloseCommand.Execute(null);
}
