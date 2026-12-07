using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Resources;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.10.2 pre-release audit, wave C (UX/A11y), plus the 1.10.3 card-grid geometry: the Manage tile as a real Button with named sibling actions, the
/// in-window modal focus contract, AA text on the surfaces it is really drawn on, pager columns, wrapping headers
/// and banners, the five dialogs (solid surface, Esc, scrolling list, live regions on text) and the Home/Onboarding
/// leftovers. Markup is read from the COMPILED BAML wherever a page can load without its view model.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class AuditWaveC1102UiTests(ThemeHost host)
{
    // ── UX-C1: Manage grid tile ─────────────────────────────────────

    [Fact]
    public void Manage_grid_tile_is_a_focusable_button_with_named_sibling_actions_revealed_on_keyboard_focus()
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var view = CompiledBaml.LoadView("Views/ManageView.xaml");
                var scroller = Logical(view).OfType<ItemsControl>().Single(i => i.Name == "TileScroller");
                var tile = new LuaTileViewModel(730, "730.lua", DateTime.UtcNow, "Counter-Strike 2", false);
                var list = new ItemsControl { ItemTemplate = scroller.ItemTemplate, ItemsSource = new[] { tile } };
                window = Offscreen(list, 400, 300);
                window.Show();
                Pump();

                var root = Visual(list).OfType<Grid>().Single(g => g.Name == "TileRoot");
                var body = Named<Button>(root, "TileButton");
                var select = Named<Wpf.Ui.Controls.Button>(root, "TileSelectButton");
                var remove = Named<Wpf.Ui.Controls.Button>(root, "TileRemoveButton");

                body.Focusable.Should().BeTrue();
                body.IsTabStop.Should().BeTrue();
                AutomationProperties.GetName(body).Should().Be("Counter-Strike 2", "the tile announces the game");
                AutomationProperties.GetName(select).Should().Be(Strings.Manage_Select);
                AutomationProperties.GetName(remove).Should().Be(Strings.Manage_RemoveGame);

                // Siblings of the tile Button, never nested inside it.
                VisualTreeHelper.GetParent(select).Should().BeSameAs(root);
                VisualTreeHelper.GetParent(remove).Should().BeSameAs(root);
                Visual(body).Skip(1).OfType<ButtonBase>().Should().BeEmpty("a Button inside a Button is unreachable");

                select.Opacity.Should().Be(0, "hidden until hover or keyboard focus");
                select.Focus().Should().BeTrue();
                Pump();
                root.IsKeyboardFocusWithin.Should().BeTrue();
                select.Opacity.Should().Be(1);
                remove.Opacity.Should().Be(1);
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    // ── 1.10.3: card grids (Manage, Depots, Fixes) ──────────────────

    // WPF-UI's implicit Button style does not stretch: a card Button that does not say so shrinks to its title.
    [Theory]
    [InlineData("ManageView", "TileScroller", 760)]
    [InlineData("ManageView", "TileScroller", 1280)]
    [InlineData("BuildsView", "GameGrid", 760)]
    [InlineData("BuildsView", "GameGrid", 1280)]
    [InlineData("FixesView", "GameScroller", 760)]
    [InlineData("FixesView", "GameScroller", 1280)]
    public void Grid_cards_fill_their_tile_and_share_one_size_whatever_the_title(string view, string grid, double width)
    {
        WithCards(view, grid, width, cards =>
        {
            foreach (var (tile, card) in cards)
            {
                var bounds = BoundsIn(card, tile);
                bounds.Left.Should().BeApproximately(0, 0.5);
                bounds.Top.Should().BeApproximately(0, 0.5);
                bounds.Width.Should().BeApproximately(248, 0.5, "the three grids share one card width");
                bounds.Width.Should().BeApproximately(tile.ActualWidth, 0.5, "no empty strip beside the card");
                bounds.Height.Should().BeApproximately(tile.ActualHeight, 0.5);

                Cover(card).ActualHeight.Should().BeApproximately(108, 0.5, "the three grids share one cover height");
                foreach (var text in Visual(card).OfType<TextBlock>().Where(t => t.IsVisible))
                    BoundsIn(text, card).Bottom.Should().BeLessThanOrEqualTo(card.ActualHeight - 1, $"'{text.Text}' is cut");
            }
        });
    }

    [Theory]
    [InlineData("ManageView", "TileScroller", 760)]
    [InlineData("ManageView", "TileScroller", 1280)]
    [InlineData("BuildsView", "GameGrid", 760)]
    [InlineData("BuildsView", "GameGrid", 1280)]
    public void Grid_card_actions_stay_inside_the_cover(string view, string grid, double width)
    {
        WithCards(view, grid, width, cards =>
        {
            foreach (var (tile, card) in cards)
            {
                var actions = Visual(tile).OfType<Wpf.Ui.Controls.Button>().ToList();
                actions.Should().HaveCount(view == "ManageView" ? 2 : 1);
                var cover = BoundsIn(Cover(card), tile);
                foreach (var action in actions)
                {
                    action.ActualWidth.Should().BeGreaterThanOrEqualTo(24, "WCAG 2.5.8 target size");
                    action.ActualHeight.Should().BeGreaterThanOrEqualTo(24, "WCAG 2.5.8 target size");
                    cover.Contains(BoundsIn(action, tile)).Should().BeTrue($"{action.Name} must not leak off the art");
                }
            }
        });
    }

    [Fact]
    public void Manage_tile_actions_are_symmetric_and_stay_inside_while_selected()
    {
        WithCards("ManageView", "TileScroller", 760, cards =>
        {
            var (tile, card) = cards[0];
            ((LuaTileViewModel)tile.DataContext).IsSelected = true;
            Pump();

            var select = Named<Wpf.Ui.Controls.Button>(tile, "TileSelectButton");
            var remove = Named<Wpf.Ui.Controls.Button>(tile, "TileRemoveButton");
            select.Opacity.Should().Be(1, "a selected tile keeps its check visible");

            var bounds = BoundsIn(card, tile);
            var left = BoundsIn(select, tile);
            var right = BoundsIn(remove, tile);
            bounds.Contains(left).Should().BeTrue();
            bounds.Contains(right).Should().BeTrue();
            (left.Left - bounds.Left).Should().BeApproximately(bounds.Right - right.Right, 0.5);
            left.Top.Should().BeApproximately(right.Top, 0.5);
        });
    }

    // Same contract as the Manage tile: focus anywhere in the card reveals its action, not only on the action itself.
    [Fact]
    public void Depots_card_reveals_remove_when_keyboard_focus_is_anywhere_inside_it()
    {
        WithCards("BuildsView", "GameGrid", 760, cards =>
        {
            var first = Named<Wpf.Ui.Controls.Button>(cards[0].Tile, "RemoveGameButton");
            var second = Named<Wpf.Ui.Controls.Button>(cards[1].Tile, "RemoveGameButton");
            first.Opacity.Should().Be(0, "hidden until hover or keyboard focus");

            cards[0].Card.Focus().Should().BeTrue();
            Pump();
            first.Opacity.Should().Be(1, "the card button has the focus");
            second.Opacity.Should().Be(0);

            first.Focus().Should().BeTrue();
            Pump();
            first.Opacity.Should().Be(1, "it stays while the focus is on it");

            cards[1].Card.Focus().Should().BeTrue();
            Pump();
            first.Opacity.Should().Be(0, "focus left the card");
            second.Opacity.Should().Be(1);
        });
    }

    // Worst case of the Depots card: saved builds only, a preset count and a 7-digit AppID, in every language.
    [Fact]
    public void Depots_card_shows_its_badges_and_app_id_whole_in_every_language()
    {
        var cultures = Directory.GetFiles(Path.Combine(AppDir(), "Resources"), "Strings.*.resx")
            .Select(f => Path.GetFileNameWithoutExtension(f)["Strings.".Length..])
            .Prepend("en").ToList();
        cultures.Should().HaveCount(30);

        var cut = new List<string>();
        foreach (string culture in cultures)
        {
            WithCards("BuildsView", "GameGrid", 760, cards =>
            {
                var (tile, card) = cards[0];
                AutomationProperties.GetName(card).Should().Be("007", "the card announces the game");

                var texts = Visual(card).OfType<TextBlock>().Where(t => t.IsVisible && t.Text != "007").ToList();
                texts.Should().HaveCount(3, "saved-builds badge, preset count and AppID");
                var remove = BoundsIn(Named<Wpf.Ui.Controls.Button>(tile, "RemoveGameButton"), tile);
                foreach (var text in texts)
                {
                    var whole = new TextBlock
                    {
                        Text = text.Text,
                        FontFamily = text.FontFamily,
                        FontSize = text.FontSize,
                        FontWeight = text.FontWeight,
                        TextWrapping = TextWrapping.Wrap,
                    };
                    whole.Measure(new Size(text.ActualWidth + 0.5, double.PositiveInfinity));
                    if (whole.DesiredSize.Height > text.ActualHeight + 0.5)
                        cut.Add($"{culture}: {text.Text}");

                    var bounds = BoundsIn(text, tile);
                    bounds.Bottom.Should().BeLessThanOrEqualTo(tile.ActualHeight - 1, $"{culture}: '{text.Text}'");
                    bounds.IntersectsWith(remove).Should().BeFalse($"{culture}: '{text.Text}' under Remove");
                }
            }, culture, item =>
            {
                item.SavedBuildsOnly = true;
                item.VariantCount = 3;
            });
        }
        cut.Should().BeEmpty("a status or an AppID that ends in an ellipsis says nothing");
    }

    // ── 1.10.3: Depots detail header ────────────────────────────────

    // 524 is the page width left at the 760 minimum window. The latest-build pill used to own a column of its own,
    // and the buttons' left margin indented whatever wrapped.
    [Fact]
    public void Depots_header_wraps_flush_with_the_title_and_cuts_nothing_in_every_language()
    {
        var cultures = Directory.GetFiles(Path.Combine(AppDir(), "Resources"), "Strings.*.resx")
            .Select(f => Path.GetFileNameWithoutExtension(f)["Strings.".Length..])
            .Prepend("en").ToList();
        cultures.Should().HaveCount(30);

        foreach (string culture in cultures)
        {
            Window? window = null;
            try
            {
                host.On(_ =>
                {
                    var previous = CultureInfo.CurrentUICulture;
                    CultureInfo.CurrentUICulture = new CultureInfo(culture);
                    try
                    {
                        var game = new LuaTileViewModel(1245620, "1245620.lua", DateTime.UtcNow,
                            "Assassin's Creed Black Flag Resynced", false)
                        { SavedBuildsOnly = true };
                        string latest = string.Format(Strings.Builds_LatestBuild, "19876543");
                        var pane = CompiledBaml.LoadView("Views/BuildsDetailPane.xaml");
                        pane.Width = 524;
                        pane.DataContext = new
                        {
                            ActiveGame = game,
                            LatestBuildLabel = latest,
                            CanOpenActiveGameFolder = true,
                            HasQuickActionFeedback = false,
                        };
                        window = Offscreen(pane, 700, 640);
                        window.Show();
                        Pump();

                        var title = Visual(pane).OfType<TextBlock>().Single(t => t.Text == game.Name);
                        var copy = Named<Wpf.Ui.Controls.Button>(pane, "CopyAppIdButton");
                        var open = Named<Wpf.Ui.Controls.Button>(pane, "OpenGameFolderButton");
                        var row = (WrapPanel)VisualTreeHelper.GetParent(copy);
                        var column = (FrameworkElement)VisualTreeHelper.GetParent(row);
                        var pill = Visual(pane).OfType<TextBlock>().Single(t => t.Text == latest);
                        double left = BoundsIn(title, pane).Left;

                        var items = row.Children.Cast<FrameworkElement>().Select(c => BoundsIn(c, pane)).ToList();
                        BoundsIn(open, pane).Top.Should().BeGreaterThan(BoundsIn(copy, pane).Top,
                            $"{culture}: the header is meant to wrap at this width");
                        for (int i = 0; i < items.Count; i++)
                        {
                            bool startsLine = i == 0 || items[i].Top >= items[i - 1].Bottom;
                            if (!startsLine) continue;
                            items[i].Left.Should().BeApproximately(left, 1, $"{culture}: a wrapped line is flush left");
                            if (i > 0)
                                (items[i].Top - items.Take(i).Max(b => b.Bottom)).Should()
                                    .BeGreaterThanOrEqualTo(6, $"{culture}: wrapped lines need air");
                        }

                        var pillBox = BoundsIn((FrameworkElement)VisualTreeHelper.GetParent(pill), pane);
                        pillBox.Left.Should().BeApproximately(left, 1, culture);
                        pillBox.Top.Should().BeGreaterThanOrEqualTo(items.Max(b => b.Bottom) + 4,
                            $"{culture}: the pill has a line of its own");

                        double right = BoundsIn(column, pane).Right;
                        right.Should().BeLessThanOrEqualTo(pane.ActualWidth);
                        items.Append(pillBox).Should().OnlyContain(b => b.Right <= right + 0.5, $"{culture}: nothing is cut");
                        // Bounds read RenderSize: a child wider than its slot keeps it and is only clipped.
                        var warning = Visual(pane).OfType<TextBlock>().Single(t => t.Text == Strings.Builds_SavedBuildsNoLua);
                        row.Children.Cast<FrameworkElement>()
                            .Concat(new FrameworkElement[] { warning, pill }.SelectMany(t =>
                                new[] { t, (FrameworkElement)VisualTreeHelper.GetParent(t) }))
                            .Where(e => LayoutInformation.GetLayoutClip(e) is not null)
                            .Should().BeEmpty($"{culture}: nothing is clipped");
                    }
                    finally
                    {
                        CultureInfo.CurrentUICulture = previous;
                    }
                });
            }
            finally
            {
                host.On(_ => window?.Close());
            }
        }
    }

    // ── UX-C2: in-window modal focus ────────────────────────────────

    [Fact]
    public void ModalFocus_cycles_inside_moves_focus_in_on_open_and_restores_it_on_close()
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var opener = new Button { Content = "open" };
                var first = new Button { Content = "first" };
                var second = new Button { Content = "second" };
                var modal = new Border
                {
                    Visibility = Visibility.Collapsed,
                    Child = new StackPanel { Children = { first, second } },
                };
                ModalFocus.SetIsModal(modal, true);
                window = Offscreen(new StackPanel { Children = { opener, modal } }, 300, 200);
                window.Show();
                Pump();

                KeyboardNavigation.GetTabNavigation(modal).Should().Be(KeyboardNavigationMode.Cycle);
                KeyboardNavigation.GetDirectionalNavigation(modal).Should().Be(KeyboardNavigationMode.Cycle);
                KeyboardNavigation.GetControlTabNavigation(modal).Should().Be(KeyboardNavigationMode.Cycle);

                opener.Focus();
                Pump();
                modal.Visibility = Visibility.Visible;
                Pump();
                first.IsKeyboardFocused.Should().BeTrue("opening moves focus to the first tab stop inside");

                second.Focus();
                modal.Visibility = Visibility.Collapsed;
                Pump();
                opener.IsKeyboardFocused.Should().BeTrue("closing gives focus back to what had it");
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    [Theory]
    [InlineData("OnboardingView", 1)]
    [InlineData("ManageDetailFlyout", 1)]
    [InlineData("FixesDetailFlyout", 2)]
    [InlineData("AddOverwriteOverlay", 1)]
    [InlineData("ConfirmOverlay", 1)]
    [InlineData("ModeView", 1)]
    [InlineData("BuildsDepotPicker", 1)]
    public void Every_in_window_modal_traps_focus(string view, int modals)
    {
        host.On(_ =>
        {
            var root = CompiledBaml.LoadView($"Views/{view}.xaml");
            var trapped = Logical(root).Where(d => ModalFocus.GetIsModal(d)).ToList();
            trapped.Should().HaveCount(modals);
            trapped.Should().OnlyContain(d => KeyboardNavigation.GetTabNavigation(d) == KeyboardNavigationMode.Cycle);
        });
    }

    [Fact]
    public void Depot_picker_dims_the_page_with_the_shared_scrim()
    {
        host.On(app =>
        {
            var picker = (Border)((UserControl)CompiledBaml.LoadView("Views/BuildsDepotPicker.xaml")).Content;
            picker.Background.Should().BeSameAs(app.FindResource("ScrimBrush"));
        });
    }

    // ── UX-H1: AA text on the surfaces it is drawn on ───────────────

    private static readonly ResourceDictionary PaletteColors = (ResourceDictionary)Application.LoadComponent(
        new Uri("/LuaTools;component/Themes/Colors.xaml", UriKind.Relative));

    public static TheoryData<string> EveryPalette() => new(AccentPalette.All.Select(p => p.Id));

    [Theory]
    [MemberData(nameof(EveryPalette))]
    public void Retuned_text_clears_AA_on_the_surface_it_sits_on_in_every_palette(string id)
    {
        var s = AccentPalette.FromId(id).SurfaceColors(new DictionaryColors(PaletteColors));
        var card = Over(s["SurfaceCardBrush"], s["SurfaceBaseBrush"]);
        var alert = (Color)ColorConverter.ConvertFromString("#38F97316");

        var pairs = new (string What, Color Text, Color Surface)[]
        {
            ("Manage/Builds added-release label: Dim on card", s["TextDimBrush"], card),
            ("Home 'Luas on board': Muted on card", s["TextMutedBrush"], card),
            ("Home tile hover: Muted on lit card", s["TextMutedBrush"], Over(s["SurfaceCardHoverBrush"], card)),
            ("Add 'Lua only' badge: Muted on tint", s["TextMutedBrush"], Over(s["SurfaceTintBrush"], card)),
            ("Plugin 'Default' chip: Secondary on strong", s["TextSecondaryBrush"], Over(s["SurfaceStrongBrush"], card)),
            ("Plugin source error: Primary on alert tint", s["TextPrimaryBrush"], Over(alert, card)),
        };

        foreach (var (what, text, surface) in pairs)
            Contrast(text, surface).Should().BeGreaterThanOrEqualTo(4.5, what);
    }

    [Theory]
    [InlineData("Views/ManageView.xaml", "{Binding AddedReleaseLabel}", "TextDimBrush")]
    [InlineData("Views/HomeView.xaml", "{x:Static res:Strings.Home_LuasOnBoard}", "TextMutedBrush")]
    [InlineData("Views/PluginView.xaml", "{Binding ActiveSourceError}", "TextPrimaryBrush")]
    public void Retuned_text_keeps_its_weight(string file, string text, string brush)
    {
        var element = ElementWith(Source(file), $"Text=\"{text}\"");
        element.Should().Contain($"Foreground=\"{{StaticResource {brush}}}\"");
    }

    [Fact]
    public void Home_tiles_keep_AA_captions_while_the_hover_overlay_is_lit()
    {
        string home = Source("Views/HomeView.xaml");
        // Dim on the lit card measures 4.26:1 and Muted on the old Elevated overlay 4.37:1.
        ElementWith(home, "x:Name=\"HoverOverlay\"\n                                        Background=")
            .Should().Contain("SurfaceCardHoverBrush");
        TextBlockElement.Matches(home).Select(m => m.Value).Where(e => e.Contains("TextDimBrush"))
            .Should().BeEmpty("captions on the Home tiles are Muted, not Dim");
    }

    // ── UX-H2: pager and page size never share a cell ───────────────

    [Theory]
    [InlineData("ManageView")]
    [InlineData("BuildsView")]
    [InlineData("FixesView")]
    public void Pager_and_results_per_page_sit_in_separate_columns_and_do_not_overlap_at_760(string view)
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var page = CompiledBaml.LoadView($"Views/{view}.xaml");
                window = Offscreen(page, 760, 640);
                window.Show();
                Pump();

                var pager = Named<Grid>(page, "PagerGroup");
                var size = Named<StackPanel>(page, "PageSizeGroup");
                var bar = (Grid)VisualTreeHelper.GetParent(pager);
                bar.ColumnDefinitions.Select(c => c.Width.GridUnitType)
                    .Should().Equal(GridUnitType.Star, GridUnitType.Auto);
                Grid.GetColumn(pager).Should().Be(0);
                Grid.GetColumn(size).Should().Be(1);

                double pagerRight = pager.TranslatePoint(new Point(pager.ActualWidth, 0), bar).X;
                double sizeLeft = size.TranslatePoint(new Point(0, 0), bar).X;
                pagerRight.Should().BeLessThanOrEqualTo(sizeLeft + 0.5);
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    // ── UX-H3: wrapping ─────────────────────────────────────────────

    [Fact]
    public void Page_header_wraps_a_long_title_instead_of_clipping()
    {
        Window? window = null;
        try
        {
            host.On(app =>
            {
                string title = string.Join(' ', Enumerable.Repeat("Ferramentas", 12));
                var header = new HeaderedContentControl
                {
                    Style = (Style)app.FindResource("PageHeaderStyle"),
                    Header = title,
                    Content = new Button { Content = "action" },
                };
                window = Offscreen(header, 420, 400);
                window.Show();
                Pump();

                var shown = Visual(header).OfType<TextBlock>().Single(t => t.Text == title);
                shown.TextWrapping.Should().Be(TextWrapping.Wrap);
                shown.ActualWidth.Should().BeLessThanOrEqualTo(header.ActualWidth);
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    [Fact]
    public void Fixes_tag_pills_wrap_beside_the_my_games_toggle()
    {
        host.On(_ =>
        {
            var bar = Named<DockPanel>(CompiledBaml.LoadView("Views/FixesView.xaml"), "TagFilterBar");
            var tags = LogicalTreeHelper.GetChildren(bar).OfType<ItemsControl>().Single();
            ((ItemsPanelTemplate)tags.ItemsPanel).LoadContent().Should().BeOfType<WrapPanel>();
        });
    }

    [Theory]
    [InlineData("Views/AboutView.xaml", "Text=\"{Binding}\"")]
    [InlineData("Views/SettingsAccountSection.xaml", "Text=\"{Binding LoginRequiredMessage}\"")]
    [InlineData("Views/DownloadView.xaml", "Text=\"{Binding Details.Name}\"")]
    public void Banner_text_wraps_and_is_not_measured_by_a_horizontal_StackPanel(string file, string text)
    {
        string source = Source(file);
        ElementWith(source, text).Should().Contain("TextWrapping=\"Wrap\"");
        string panel = NearestOpenPanel(source, source.IndexOf(text, StringComparison.Ordinal));
        panel.Should().NotMatchRegex("^<StackPanel[^>]*Orientation=\"Horizontal\"", file);
    }

    [Fact]
    public void Drop_zone_text_column_gets_a_finite_width_and_wraps()
    {
        host.On(_ =>
        {
            var content = Named<DockPanel>(CompiledBaml.LoadView("Views/DropZone.xaml"), "DropContent");
            var texts = Logical(content).OfType<TextBlock>().ToList();
            texts.Should().HaveCountGreaterThanOrEqualTo(3);
            texts.Should().OnlyContain(t => t.TextWrapping == TextWrapping.Wrap);
        });
    }

    // ── UX-H4: dialogs ──────────────────────────────────────────────

    [Theory]
    [InlineData("GameCleanupDialog")]
    [InlineData("RemoveGameDialog")]
    [InlineData("SaveBackupDialog")]
    [InlineData("LaunchOptionsDialog")]
    [InlineData("LaunchOverridesDialog")]
    public void Dialogs_paint_the_solid_base_surface_and_close_on_Esc(string dialog)
    {
        host.On(app =>
        {
            var window = (Wpf.Ui.Controls.FluentWindow)CompiledBaml.LoadView($"Views/{dialog}.xaml");
            try
            {
                window.WindowBackdropType.Should().Be(Wpf.Ui.Controls.WindowBackdropType.None);
                ((SolidColorBrush)window.Background).Color
                    .Should().Be(((SolidColorBrush)app.FindResource("SurfaceBaseBrush")).Color);
                Logical(window).OfType<Button>().Count(b => b.IsCancel).Should().Be(1, "Esc closes the dialog");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Save_backup_folder_list_scrolls_inside_its_cap()
    {
        host.On(_ =>
        {
            var window = (Window)CompiledBaml.LoadView("Views/SaveBackupDialog.xaml");
            try
            {
                var scroller = Named<ScrollViewer>(window, "LocationsScroller");
                scroller.MaxHeight.Should().Be(130);
                scroller.VerticalScrollBarVisibility.Should().Be(ScrollBarVisibility.Auto);
                scroller.Content.Should().BeOfType<ItemsControl>();
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static readonly Regex TextBlockElement = new(@"<TextBlock\b[^>]*?/?>", RegexOptions.Singleline);

    [Fact]
    public void Live_regions_sit_on_text_and_every_error_text_announces_itself()
    {
        var pages = Directory.GetFiles(Path.Combine(AppDir(), "Views"), "*.xaml")
            .Append(Path.Combine(AppDir(), "MainWindow.xaml"));
        var misplaced = new List<string>();
        var silent = new List<string>();
        foreach (string page in pages)
        {
            string xaml = File.ReadAllText(page).Replace("\r\n", "\n");
            foreach (Match m in Regex.Matches(xaml, @"AutomationProperties\.LiveSetting="""))
            {
                var tag = Regex.Match(xaml[xaml.LastIndexOf('<', m.Index)..], @"^<([\w:.]+)").Groups[1].Value;
                if (tag is not ("TextBlock" or "Setter"))
                    misplaced.Add($"{Path.GetFileName(page)}: {tag}");
            }
            foreach (Match m in TextBlockElement.Matches(xaml))
            {
                bool isError = Regex.IsMatch(m.Value, @"Text=""\{Binding [\w.]*(?:Error|Failure)\w*\}""")
                    || (m.Value.Contains("DangerBrush") && m.Value.Contains("Text=\"{Binding"));
                if (isError && !m.Value.Contains("LiveSetting"))
                    silent.Add($"{Path.GetFileName(page)}: {Regex.Match(m.Value, @"Text=""([^""]*)""").Groups[1].Value}");
            }
        }
        misplaced.Should().BeEmpty("a Border/Panel has no UIA name, so Narrator announces nothing");
        silent.Should().BeEmpty("an error that appears must be announced");
    }

    // ── UX-H5: Home and Onboarding ──────────────────────────────────

    [Theory]
    [InlineData("HomeView")]
    [InlineData("ManageView")]
    public void No_button_is_nested_inside_another_button(string view)
    {
        host.On(_ =>
        {
            var root = CompiledBaml.LoadView($"Views/{view}.xaml");
            var nested = Logical(root).OfType<ButtonBase>()
                .Where(b => Logical(b).Skip(1).OfType<ButtonBase>().Any())
                .Select(b => b.Name).ToList();
            nested.Should().BeEmpty();
        });
    }

    [Fact]
    public void Home_plugin_install_is_a_sibling_of_the_plugin_card()
    {
        host.On(_ =>
        {
            var home = CompiledBaml.LoadView("Views/HomeView.xaml");
            var card = Named<Button>(home, "PluginCard");
            var install = Named<Wpf.Ui.Controls.Button>(home, "PluginInstallButton");
            LogicalTreeHelper.GetParent(install).Should().BeSameAs(LogicalTreeHelper.GetParent(card));
            AutomationProperties.GetName(install).Should().Be(Strings.Plugin_Btn_Install);
        });
    }

    [Fact]
    public void Home_Esc_cancels_the_drop_overwrite_confirm()
    {
        string code = Source("Views/HomeView.xaml.cs");
        code.Should().Contain("protected override void OnPreviewKeyDown(KeyEventArgs e)");
        code.Should().Contain("e.Key != Key.Escape || !_viewModel.Drop.IsConfirming");
        code.Should().Contain("_viewModel.Drop.CancelOverwriteCommand.Execute(null);");
    }

    [Fact]
    public void Onboarding_card_scrolls_on_a_short_window()
    {
        host.On(_ =>
        {
            var onboarding = CompiledBaml.LoadView("Views/OnboardingView.xaml");
            var card = Logical(onboarding).OfType<Border>().Single(ModalFocus.GetIsModal);
            card.Child.Should().BeOfType<ScrollViewer>()
                .Which.VerticalScrollBarVisibility.Should().Be(ScrollBarVisibility.Auto);
        });
    }

    // ── PERF-H2 guard: no ring spins while hidden ───────────────────

    [Fact]
    public void No_ProgressRing_is_statically_indeterminate()
    {
        var files = Directory.GetFiles(Path.Combine(AppDir(), "Views"), "*.xaml")
            .Concat(Directory.GetFiles(Path.Combine(AppDir(), "Themes"), "*.xaml"))
            .Append(Path.Combine(AppDir(), "MainWindow.xaml"));
        files.Where(f => File.ReadAllText(f).Contains("IsIndeterminate=\"True\""))
            .Select(Path.GetFileName).Should().BeEmpty("bind it to IsVisible so a collapsed ring stops animating");
    }

    // ── helpers ─────────────────────────────────────────────────────

    /// <summary>Lays out a short-titled and a long-titled item of a view's grid template side by side.</summary>
    private void WithCards(string view, string grid, double width, Action<List<(FrameworkElement Tile, Button Card)>> assert,
        string? culture = null, Action<LuaTileViewModel>? arrange = null)
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var previous = CultureInfo.CurrentUICulture;
                if (culture is not null) CultureInfo.CurrentUICulture = new CultureInfo(culture);
                try
                {
                    var page = CompiledBaml.LoadView($"Views/{view}.xaml");
                    var scroller = Logical(page).OfType<ItemsControl>().Single(i => i.Name == grid);
                    var items = new[]
                    {
                        CardItem(view, 1245620, "007"),
                        CardItem(view, 2, "Assassin's Creed Black Flag Resynced"),
                    };
                    if (arrange is not null) arrange((LuaTileViewModel)items[0]);
                    var list = new ItemsControl
                    {
                        ItemTemplate = scroller.ItemTemplate,
                        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel))),
                        ItemsSource = items,
                    };
                    window = Offscreen(list, width, 640);
                    window.Show();
                    Pump();

                    assert([.. Enumerable.Range(0, 2).Select(i =>
                    {
                        var container = list.ItemContainerGenerator.ContainerFromIndex(i);
                        var tile = (FrameworkElement)VisualTreeHelper.GetChild(container, 0);
                        // Fixes: the template root IS the card. Manage/Depots: a Grid holding it beside the actions.
                        var card = tile as Button ?? Visual(tile).OfType<Button>().First(b => b is not Wpf.Ui.Controls.Button);
                        return (tile, card);
                    })]);
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previous;
                }
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    private static object CardItem(string view, long appId, string name) => view == "FixesView"
        ? new FixGameCardVm(new DenuvoGameListing { AppId = $"{appId}", Name = name, FixCount = 1 })
        : new LuaTileViewModel(appId, $"{appId}.lua", DateTime.UtcNow, name, false);

    private static Border Cover(Button card) =>
        Visual(card).OfType<Border>().First(b => b.Background is ImageBrush);

    private static Rect BoundsIn(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var node in Logical(child))
                yield return node;
    }

    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
        Logical(root).Concat(Visual(root)).OfType<T>().First(e => e.Name == name);

    private static Window Offscreen(UIElement content, double width, double height) => new()
    {
        Width = width,
        Height = height,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
        Content = content,
    };

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static Color Over(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        byte Mix(byte f, byte b) => (byte)Math.Round(f * a + b * (1.0 - a));
        return Color.FromRgb(Mix(fg.R, bg.R), Mix(fg.G, bg.G), Mix(fg.B, bg.B));
    }

    private static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The whole opening tag of the single element carrying <paramref name="attribute"/>.</summary>
    private static string ElementWith(string xaml, string attribute)
    {
        int at = xaml.IndexOf(attribute, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, attribute);
        xaml.IndexOf(attribute, at + 1, StringComparison.Ordinal).Should().Be(-1, $"{attribute} must be unique");
        int start = xaml.LastIndexOf('<', at);
        return xaml[start..(xaml.IndexOf('>', at) + 1)];
    }

    /// <summary>Opening tag of the innermost StackPanel/DockPanel/WrapPanel/Grid still open at <paramref name="at"/>.</summary>
    private static string NearestOpenPanel(string xaml, int at)
    {
        var open = new Stack<(string Name, int Start)>();
        foreach (Match m in Regex.Matches(xaml[..at], @"<(/?)(StackPanel|DockPanel|WrapPanel|Grid)\b[^>]*?(/?)>"))
        {
            if (m.Groups[1].Value == "/") open.Pop();
            else if (m.Groups[3].Value != "/") open.Push((m.Groups[2].Value, m.Index));
        }
        var (_, start) = open.Peek();
        return xaml[start..(xaml.IndexOf('>', start) + 1)];
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(AppDir(), relative)).Replace("\r\n", "\n");

    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "LuaToolsGui");
    }
}
