using System.Windows.Controls;
using LuaToolsGui.Themes;

namespace LuaToolsGui.Views;

/// <summary>The Add page's top-seller spotlight (1.10.1): a widescreen card for top sellers #1..#5.</summary>
public partial class AddSpotlightCard : UserControl
{
    public AddSpotlightCard()
    {
        InitializeComponent();
        // ‹ › swap the spotlit game: fade the new one in (snaps under reduced motion, like every entrance here).
        SpotlightContent.DataContextChanged += (_, e) =>
        {
            if (IsLoaded && e.NewValue is not null)
                Motion.AnimateEntrance(SpotlightContent, fromX: 8, duration: Motion.ModeSwitchDuration);
        };
    }
}
