using System.Windows;
using System.Windows.Media;
using AwesomeAssertions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The startup guard 1.9.0 lacked: every resource App.xaml and the app's own Themes/*.xaml declare, realized from
/// the COMPILED BAML the exe loads (ThemeHost loads app.baml, not the source).
///
/// <para>
/// Application resources are deferred: a broken entry throws only when something first asks for it, which for
/// NavUpdateBadgeStyle was MainWindow.InitializeComponent — so the app died before showing a window. Asking for
/// every key here turns that into a failed test, whichever window or page would have hit it first.
/// </para>
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class CompiledAppResourcesTests(ThemeHost host)
{
    [Fact]
    public void Every_app_resource_loads_from_the_compiled_BAML()
    {
        host.On(app =>
        {
            var failures = new List<string>();
            foreach (var dictionary in OwnDictionaries(app.Resources))
            {
                foreach (object key in dictionary.Keys.Cast<object>().ToList())
                {
                    // A deferred entry that failed once (another test asked first) reads back as null afterwards.
                    // Template content is deferred too: load it, or a trap inside a template only shows when applied.
                    try
                    {
                        object? value = dictionary[key];
                        if (value is null) failures.Add($"{key}: null (failed to load earlier)");
                        foreach (var template in Templates(value)) template.LoadContent();
                    }
                    catch (Exception ex) { failures.Add($"{key}: {ex.GetBaseException().GetType().Name}: {ex.GetBaseException().Message}"); }
                }
            }

            failures.Should().BeEmpty("every App.xaml / Themes resource must load from the shipped BAML");
        });
    }

    [Fact]
    public void The_update_dot_paints_with_the_live_accent_brush()
    {
        host.On(app =>
        {
            var badge = new Wpf.Ui.Controls.InfoBadge { Style = (Style)app.FindResource("NavUpdateBadgeStyle") };
            badge.ApplyTemplate().Should().BeTrue();
            badge.Measure(new Size(20, 20));

            var dot = (System.Windows.Shapes.Ellipse)badge.Template.FindName("Dot", badge);
            dot.Fill.Should().BeSameAs(app.FindResource("AccentBrush"), "the accent switch repaints that one brush in place");
            badge.DesiredSize.Should().Be(new Size(6, 6));
            badge.Focusable.Should().BeFalse("the dot must never be a tab stop");
            badge.IsTabStop.Should().BeFalse();
        });
    }

    public static TheoryData<string> EveryPalette() => new(Themes.AccentPalette.All.Select(p => p.Id));

    [Theory]
    [MemberData(nameof(EveryPalette))]
    public void The_update_dot_stands_out_from_the_rail_in_every_palette(string id)
    {
        host.On(app =>
        {
            try
            {
                LuaToolsGui.App.ApplyAccentPalette(Themes.AccentPalette.FromId(id));
                var badge = new Wpf.Ui.Controls.InfoBadge { Style = (Style)app.FindResource("NavUpdateBadgeStyle") };
                badge.ApplyTemplate().Should().BeTrue();

                var dot = ((SolidColorBrush)((System.Windows.Shapes.Ellipse)badge.Template.FindName("Dot", badge)).Fill).Color;
                var rail = ((SolidColorBrush)app.FindResource("SurfaceBaseBrush")).Color;
                var card = ((SolidColorBrush)app.FindResource("SurfaceRaisedBrush")).Color;

                // WCAG 1.4.11: a graphical object that carries meaning needs 3:1 against what is around it.
                Wcag.Contrast(dot, rail).Should().BeGreaterThanOrEqualTo(3.0, $"update dot on the rail ({id})");
                Wcag.Contrast(dot, card).Should().BeGreaterThanOrEqualTo(3.0, $"update dot on a card ({id})");
            }
            finally { LuaToolsGui.App.ApplyAccentPalette(Themes.AccentPalette.Amethyst); }
        });
    }


    /// <summary>The value itself if it is a template, or every template a style's setters (and BasedOn chain) set.</summary>
    private static IEnumerable<FrameworkTemplate> Templates(object? value)
    {
        if (value is FrameworkTemplate template) yield return template;
        for (var style = value as Style; style is not null; style = style.BasedOn)
        {
            foreach (var setter in style.Setters.OfType<Setter>())
                if (setter.Value is FrameworkTemplate setTemplate) yield return setTemplate;
        }
    }

    /// <summary>App.xaml's dictionary and the app's own merged ones (Themes/*.xaml); WPF-UI's are not ours to test.</summary>
    private static IEnumerable<ResourceDictionary> OwnDictionaries(ResourceDictionary root)
    {
        yield return root;
        foreach (var merged in root.MergedDictionaries)
        {
            if (merged.Source?.OriginalString.Contains("/Themes/", StringComparison.Ordinal) == true)
                yield return merged;
        }
    }
}
