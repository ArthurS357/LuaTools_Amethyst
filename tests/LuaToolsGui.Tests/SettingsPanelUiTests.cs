using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The modernized Settings page with its two child sections, rendered for real: layout at the minimum and a
/// desktop height, the virtualized backup list, the critical flows still wired to their buttons, and a live
/// accent switch. No network (404 stub), everything under %TEMP%, Steam control stubbed.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class SettingsPanelUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-settings-panel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed record Page(
        SettingsView View, SettingsViewModel Settings, BackupCleanupViewModel Backups, ManifestBackupViewModel Manifest);

    private Page Build()
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var handler = new NotFoundHandler();
        var store = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var steam = new SteamService(store);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var toast = new ToastService();
        var settings = new SettingsViewModel(store, new AuthService(handler, Path.Combine(_root, "auth.dat")), steam,
            new HubcapService(handler, TimeSpan.FromSeconds(5)));
        var backups = new BackupCleanupViewModel(new BackupService(), steam, toast,
            new LaunchOptionsService(() => Path.Combine(steamRoot, "appcache", "appinfo.vdf"), () => false, () => { }, () => { },
                new LaunchModStore(Path.Combine(_root, "launchmods.json")), Path.Combine(_root, "appinfo-backup")));
        var installer = new LuaInstaller(steam, store, cache, new LuaVault(() => steam.StPlugInDir, Path.Combine(_root, "vault")));
        var manifest = new ManifestBackupViewModel(store, new ManifestBackupService(
            store, steam, installer, new SteamAppListCache(Path.Combine(_root, "applist.json"), handler), toast));
        return new Page(new SettingsView(settings, backups, manifest), settings, backups, manifest);
    }

    [Fact]
    public void A_login_redirect_or_code_focus_lands_on_the_General_tab_whatever_tab_was_left_open() =>
        host.On(_ =>
        {
            var page = Build();

            // SettingsViewModel is a singleton: the last visit may have left Appearance open, where the
            // login banner and the sign-in button are collapsed.
            page.Settings.SelectedCategory = SettingsCategory.Appearance;
            page.Settings.ShowLoginRequired(Resources.Strings.Settings_LoginRequired);
            page.Settings.SelectedCategory.Should().Be(SettingsCategory.General, "the login banner lives on General");

            // A second redirect with the SAME message while the banner is still up (no property change).
            page.Settings.SelectedCategory = SettingsCategory.Appearance;
            page.Settings.ShowLoginRequired(Resources.Strings.Settings_LoginRequired);
            page.Settings.SelectedCategory.Should().Be(SettingsCategory.General, "every redirect lands on General");
            page.Settings.LoginRequiredMessage.Should().Be(Resources.Strings.Settings_LoginRequired);

            page.Settings.SelectedCategory = SettingsCategory.BackupMaintenance;
            page.Settings.RequestCodeFocus();
            page.Settings.SelectedCategory.Should().Be(SettingsCategory.General, "the /login code box lives on General");

            // Dismissing the banner is not a redirect: it must not yank the user off the tab they chose.
            page.Settings.SelectedCategory = SettingsCategory.Appearance;
            page.Settings.LoginRequiredMessage = null;
            page.Settings.SelectedCategory.Should().Be(SettingsCategory.Appearance);
        });

    [Theory]
    [InlineData(560)]
    [InlineData(760)]
    public void Settings_lays_out_scrollable_at_min_and_desktop_heights_with_every_critical_flow_wired(int height)
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                window = Offscreen(page.View, 760, height);
                window.Show();
                window.UpdateLayout();
                Flush();

                var content = page.View.ContentHost;
                content.MaxWidth.Should().Be(960, "Settings shares the 960 px column of the other pages");
                content.Opacity.Should().Be(1, "reduced motion lands the entrance at rest");
                content.ActualWidth.Should().BeGreaterThan(0);

                var scroller = Descendant<ScrollViewer>(page.View);

                // Tab 1: General (default) — Account, Hubcap, Language & Startup
                page.Settings.SelectedCategory.Should().Be(SettingsCategory.General);
                page.View.GeneralPanel.IsVisible.Should().BeTrue();
                page.View.InstallNetworkPanel.IsVisible.Should().BeFalse();
                page.View.BackupMaintenancePanel.IsVisible.Should().BeFalse();
                page.View.AppearancePanel.IsVisible.Should().BeFalse();
                scroller.ScrollableHeight.Should().BeGreaterThan(0, $"the General tab scrolls at {height} px instead of squeezing sections");
                HasButtonFor(page.View, page.Settings.SignInCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Settings.ValidateAndSaveHubcapKeyCommand).Should().BeTrue();

                // Tab 2: Install & Network — Install behavior, Network, Steam & Save folders
                page.View.TabInstallNetwork.IsChecked = true;
                window.UpdateLayout();
                Flush();
                page.Settings.SelectedCategory.Should().Be(SettingsCategory.InstallNetwork);
                page.View.InstallNetworkPanel.IsVisible.Should().BeTrue();
                page.View.SteamSection.ActualHeight.Should().BeGreaterThan(0);
                HasButtonFor(page.View, page.Settings.OverrideSteamFolderCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Settings.ChangeSaveBackupFolderCommand).Should().BeTrue();

                // Tab 3: Backup & Maintenance — Manifest Backup + Backups + Clear AppInfo
                page.View.TabBackupMaintenance.IsChecked = true;
                window.UpdateLayout();
                Flush();
                page.Settings.SelectedCategory.Should().Be(SettingsCategory.BackupMaintenance);
                page.View.BackupMaintenancePanel.IsVisible.Should().BeTrue();
                page.View.ManifestBackupSection.ActualHeight.Should().BeGreaterThan(0);
                page.View.BackupsSection.ActualHeight.Should().BeGreaterThan(0);
                HasButtonFor(page.View, page.Manifest.BackupAllCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Manifest.VerifyCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Manifest.CancelRunCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Backups.ClearAppInfoCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Backups.DeleteSelectedCommand).Should().BeTrue();

                // Tab 4: Appearance — Visual palette swatches + Glassmorphism
                page.View.TabAppearance.IsChecked = true;
                window.UpdateLayout();
                Flush();
                page.Settings.SelectedCategory.Should().Be(SettingsCategory.Appearance);
                page.View.AppearancePanel.IsVisible.Should().BeTrue();
                page.View.AccentPicker.Items.Count.Should().Be(AccentPalette.All.Count, "every palette swatch card is offered");
                System.Windows.Automation.AutomationProperties.GetName(page.View.AccentPicker)
                    .Should().Be(LuaToolsGui.Resources.Strings.Settings_Accent);
                LogicalAll(page.View.AppearancePanel).OfType<Wpf.Ui.Controls.Button>().Should().BeEmpty(
                    "1-click swatch cards replace the redundant Apply button");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void The_backup_list_virtualizes_inside_its_bounded_height()
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                page.Settings.IsBackupMaintenanceCategory = true;
                window = Offscreen(page.View, 900, 760);
                window.Show();
                window.UpdateLayout();
                Flush(); // let the Loaded rescan (empty Steam root) finish first

                for (int i = 0; i < 120; i++)
                    page.Backups.Entries.Add(new BackupEntryViewModel(new BackupEntry(
                        $"AmethystTool-backup-{i}", Path.Combine(_root, $"b{i}"), DateTime.UtcNow, 10, 1, BackupKind.AmethystTool)));
                window.UpdateLayout();
                Flush();

                var list = page.View.BackupsSection.BackupList;
                VirtualizingPanel.GetIsVirtualizing(list).Should().BeTrue();
                list.ActualHeight.Should().BeLessThanOrEqualTo(240);
                list.ItemContainerGenerator.ContainerFromIndex(0).Should().NotBeNull();
                list.ItemContainerGenerator.ContainerFromIndex(119).Should().BeNull("120 rows in 240 px must not all be realized");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void Settings_follows_a_live_accent_switch()
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var page = Build();
                window = Offscreen(page.View, 760, 700);
                window.Show();
                window.UpdateLayout();

                // The Hubcap link paints with AccentBrush: what the page shows must follow the switch.
                var link = Logical<System.Windows.Documents.Hyperlink>(page.View);
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Green);
                window.UpdateLayout();
                var green = ((SolidColorBrush)link.Foreground).Color;
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Red);
                window.UpdateLayout();
                var red = ((SolidColorBrush)link.Foreground).Color;

                red.Should().NotBe(green);
                red.Should().Be(((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color);
                page.View.ContentHost.ActualHeight.Should().BeGreaterThan(0, "the page survives a live repaint");
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
            });
        }
    }

    [Fact]
    public void Settings_tab_bar_uses_high_contrast_foregrounds_across_all_accent_palettes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        string xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "LuaToolsGui", "Views", "SettingsView.xaml"));
        xaml.Should().Contain("TabBarContainerStyle");
        xaml.Should().Contain("TabBarItemStyle");
        xaml.Should().NotContain("CategoryTabPillStyle");

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                window = Offscreen(page.View, 900, 700);
                window.Show();
                window.UpdateLayout();
                Flush();

                RadioButton[] tabs =
                [
                    page.View.TabGeneral,
                    page.View.TabInstallNetwork,
                    page.View.TabBackupMaintenance,
                    page.View.TabAppearance,
                ];

                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    window.UpdateLayout();
                    Flush();

                    var primaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextPrimaryBrush")).Color;
                    var secondaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextSecondaryBrush")).Color;
                    var baseBg = ((SolidColorBrush)Application.Current.TryFindResource("SurfaceBaseBrush")).Color;
                    var elevatedOverlay = ((SolidColorBrush)Application.Current.TryFindResource("SurfaceElevatedBrush")).Color;
                    var activeSurface = CompositeOver(elevatedOverlay, baseBg);

                    Contrast(primaryColor, activeSurface).Should().BeGreaterThanOrEqualTo(4.5, $"active tab text on {palette.Id}");
                    Contrast(secondaryColor, baseBg).Should().BeGreaterThanOrEqualTo(4.5, $"inactive tab text on {palette.Id}");

                    foreach (var tab in tabs)
                    {
                        var expected = tab.IsChecked == true ? primaryColor : secondaryColor;
                        ((SolidColorBrush)tab.Foreground).Color.Should().Be(expected, $"{tab.Name} under {palette.Id}");

                        var label = VisualTreeHelpers.FindDescendant<TextBlock>(tab);
                        label.Should().NotBeNull();
                        ((SolidColorBrush)label!.Foreground).Color.Should().Be(expected,
                            $"inner TextBlock on {tab.Name} under {palette.Id} must never inherit dark black");
                    }
                }

                // Switching active tab moves TextPrimaryBrush onto the newly selected tab.
                page.View.TabInstallNetwork.IsChecked = true;
                window.UpdateLayout();
                Flush();

                var activeColor = ((SolidColorBrush)Application.Current.TryFindResource("TextPrimaryBrush")).Color;
                var inactiveColor = ((SolidColorBrush)Application.Current.TryFindResource("TextSecondaryBrush")).Color;
                ((SolidColorBrush)page.View.TabInstallNetwork.Foreground).Color.Should().Be(activeColor);
                ((SolidColorBrush)page.View.TabGeneral.Foreground).Color.Should().Be(inactiveColor);
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Theory]
    [InlineData(560)]
    [InlineData(960)]
    public void Appearance_swatch_cards_render_from_BAML_select_live_and_fit_responsive_widths(int width)
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var compiled = CompiledBaml.LoadView("Views/SettingsView.xaml");
                compiled.Measure(new Size(width, 700));
                compiled.Arrange(new Rect(0, 0, width, 700));

                var page = Build();
                page.Settings.ApplyAccentPalette = p => LuaToolsGui.App.ApplyAccentPalette(p);
                page.Settings.SelectedCategory = SettingsCategory.Appearance;
                window = Offscreen(page.View, width, 700);
                window.Show();
                window.UpdateLayout();
                Flush();

                var cards = VisualAll(page.View.AccentPicker).OfType<RadioButton>().ToList();
                cards.Should().HaveCount(AccentPalette.All.Count);
                var expectedFocusStyle = Application.Current.FindResource("DefaultControlFocusVisualStyle");

                for (int i = 0; i < AccentPalette.All.Count; i++)
                {
                    var card = cards[i];
                    var option = page.Settings.AccentOptions[i];

                    System.Windows.Automation.AutomationProperties.GetName(card).Should().Be(option.Display);
                    card.FocusVisualStyle.Should().BeSameAs(expectedFocusStyle);
                    card.ActualWidth.Should().BeGreaterThan(0);
                    card.ActualHeight.Should().BeGreaterThan(0);
                    card.TranslatePoint(new Point(card.ActualWidth, 0), page.View.AccentPicker).X
                        .Should().BeLessThanOrEqualTo(page.View.AccentPicker.ActualWidth + 1, $"no horizontal clipping at {width} px");

                    var ellipse = VisualAll(card).OfType<System.Windows.Shapes.Ellipse>().Single();
                    ((SolidColorBrush)ellipse.Fill).Color.Should().Be((Color)Application.Current.TryFindResource(option.AccentKey));
                }

                cards[0].IsChecked.Should().BeTrue();
                cards[1].Command!.Execute(cards[1].CommandParameter);
                window.UpdateLayout();
                Flush();

                page.Settings.AppliedAccentId.Should().Be(AccentPalette.Green.Id);
                cards[1].IsChecked.Should().BeTrue();
                cards[0].IsChecked.Should().BeFalse();
                ((SolidColorBrush)Application.Current.TryFindResource("SurfaceBaseBrush")).Color
                    .Should().Be((Color)Application.Current.TryFindResource(AccentPalette.Green.Neutrals.SurfaceBaseKey));
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    private static Color CompositeOver(Color fg, Color bg)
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

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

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

    private static bool HasButtonFor(DependencyObject root, System.Windows.Input.ICommand command) =>
        LogicalAll(root).OfType<Button>().Any(b => ReferenceEquals(b.Command, command));

    private static T Logical<T>(DependencyObject root) where T : DependencyObject =>
        LogicalAll(root).OfType<T>().First();

    private static IEnumerable<DependencyObject> LogicalAll(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
        }
    }

    private static T Descendant<T>(DependencyObject root) where T : DependencyObject =>
        VisualTreeHelpers.FindDescendant<T>(root) ?? throw new InvalidOperationException($"no {typeof(T).Name}");

    private static IEnumerable<DependencyObject> VisualAll(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }
}
