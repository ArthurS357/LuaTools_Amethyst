using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Modal list of every game whose launch options were edited, opened from the Manage page.</summary>
public partial class LaunchOverridesDialog : Wpf.Ui.Controls.FluentWindow
{
    public LaunchOverridesDialog(LaunchOverridesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        // A restore in progress has already closed Steam: keep the window, and its result, on screen.
        Closing += (_, e) => e.Cancel = viewModel.RestoreAllCommand.IsRunning;
    }
    // Close is IsCancel (Esc or click → DialogResult = false), so no Click handler is needed.
}
