using System.IO;
using System.Windows;
using AwesomeAssertions;
using LuaToolsGui.Themes;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>Every control added in 1.11.0 loads from the compiled BAML the exe uses, lays out in the 760 x 560
/// minimum window, sits in the folder the design ratchet scans and keeps clear of the 800-line cap.</summary>
[Collection(ThemeHostCollection.Name)]
public sealed class NewViews111Tests(ThemeHost host)
{
    public static TheoryData<string> Views() =>
    [
        "VaultView",
        "SettingsSafetySection",
        "ActivityCenterOverlay",
        "BuildsCompareOverlay",
        "ModeEngineToolsSection",
        "CommandPaletteOverlay",
    ];

    [Theory]
    [MemberData(nameof(Views))]
    public void New_view_loads_from_compiled_baml_and_lays_out_at_760x560_on_every_palette(string name)
    {
        string path = Path.Combine(Ui111.RepoRoot(), "src", "LuaToolsGui", "Views", name + ".xaml");
        File.Exists(path).Should().BeTrue();
        File.Exists(path + ".cs").Should().BeTrue();
        File.ReadAllLines(path).Length.Should().BeLessThan(800);
        File.ReadAllText(path).Should().NotContain("\u2014", "no em dash in new markup");

        try
        {
            host.On(_ =>
            {
                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    var view = CompiledBaml.LoadView($"Views/{name}.xaml");
                    view.Measure(new Size(760, 560));
                    view.Arrange(new Rect(0, 0, 760, 560));
                    view.DesiredSize.Width.Should().BeLessThanOrEqualTo(760, $"{name} on {palette.Id}");
                }
            });
        }
        finally
        {
            host.On(_ => LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst));
        }
    }

    /// <summary>Modal text (Activity Center) over the scrim and the overlay card, rows on the ghost surface:
    /// WCAG AA 4.5:1 on all four palettes.</summary>
    [Fact]
    public void Overlay_text_meets_wcag_aa_on_every_palette()
    {
        try
        {
            host.On(_ =>
            {
                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    string[] card = ["SurfaceBaseBrush", "ScrimBrush", "SurfaceOverlayBrush"];
                    string[] row = [.. card, "SurfaceGhostBrush"];
                    foreach (string text in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "SuccessTextBrush", "DangerBrush" })
                    {
                        Ui111.TextContrast(text, card).Should().BeGreaterThanOrEqualTo(4.5, $"{text} on the card, {palette.Id}");
                        Ui111.TextContrast(text, row).Should().BeGreaterThanOrEqualTo(4.5, $"{text} on a row, {palette.Id}");
                    }
                    // Comparator rows (added / removed / changed) and flagged sandbox items: primary text on a tint.
                    foreach (string tint in new[] { "SuccessTintBrush", "AlertTintBrush", "WarningTintBrush" })
                    {
                        Ui111.TextContrast("TextPrimaryBrush", [.. card, tint]).Should().BeGreaterThanOrEqualTo(4.5, $"{tint}, {palette.Id}");
                        Ui111.TextContrast("TextPrimaryBrush", ["SurfaceBaseBrush", "SurfaceCardBrush", tint]).Should().BeGreaterThanOrEqualTo(4.5, $"{tint} on a card, {palette.Id}");
                    }
                }
            });
        }
        finally
        {
            host.On(_ => LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst));
        }
    }

    [Fact]
    public void BuildsCompareOverlay_enforces_ModalFocus_cycle_entry_and_return()
    {
        host.On(_ =>
        {
            var overlay = CompiledBaml.LoadView("Views/BuildsCompareOverlay.xaml");
            var dialog = (DependencyObject)overlay.FindName("DialogCard");
            LuaToolsGui.Views.ModalFocus.GetIsModal(dialog).Should().BeTrue();
            var live = new LuaToolsGui.Views.BuildsCompareOverlay();
            LuaToolsGui.Views.ModalFocus.GetIsModal(live.Dialog).Should().BeTrue();
        });
    }
}
