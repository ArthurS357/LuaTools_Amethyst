using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Dark modal displaying the offline AmethystTool × Steam local health scan result.</summary>
public partial class HealthScanOverlay : UserControl
{
    public HealthScanOverlay() => InitializeComponent();

    internal Border Dialog => DialogCard;

    private void Scrim_Click(object sender, MouseButtonEventArgs e) =>
        (DataContext as HealthScanViewModel)?.CloseOverlayCommand.Execute(null);

    private void ActionButton_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible) return;
                if (Keyboard.FocusedElement is not DependencyObject focused
                    || !DialogCard.IsAncestorOf(focused)
                    || (focused is UIElement ui && (!ui.IsVisible || !ui.IsEnabled)))
                {
                    CloseHealthOverlayButton.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }
}
