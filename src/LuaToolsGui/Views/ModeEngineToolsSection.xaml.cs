using System.Windows.Controls;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>Engine diagnostics under the AmethystTool card. Re-reads the config each time it is shown, so a
/// level edited by hand or an engine just installed is what the selector shows.</summary>
public partial class ModeEngineToolsSection : UserControl
{
    public ModeEngineToolsSection()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) (DataContext as EngineToolsViewModel)?.Load();
        };
        DataContextChanged += (_, e) =>
        {
            if (IsVisible) (e.NewValue as EngineToolsViewModel)?.Load();
        };
    }
}
