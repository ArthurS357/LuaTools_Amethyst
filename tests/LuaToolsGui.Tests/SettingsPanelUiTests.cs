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
        SettingsView View, SettingsViewModel Settings, BackupCleanupViewModel Backups, ManifestBackupViewModel Manifest,
        HealthScanViewModel HealthScan, SettingsService Store);

    private Page Build(Action<SettingsService>? seed = null)
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var handler = new NotFoundHandler();
        var store = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        seed?.Invoke(store);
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
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var gh = new GithubProxy(handler);
        var unlocker = new UnlockerService(steam, store, cache, gh, new DownloadNotice(), manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var amethyst = new AmethystToolService(steam, gh, new DownloadNotice(), manifests, removal, unlocker)
        {
            StateDirectoryOverride = Path.Combine(_root, "amethyst-state"),
        };
        var healthScan = new HealthScanViewModel(
            new AmethystHealthScanService(steam, amethyst, manifests, Path.Combine(_root, "health-state")),
            store,
            toast);
        return new Page(new SettingsView(settings, backups, manifest, healthScan), settings, backups, manifest, healthScan, store);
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

                // Tab 3: Backup & Maintenance — Health Scan + Manifest Backup + Backups + Clear AppInfo
                page.View.TabBackupMaintenance.IsChecked = true;
                window.UpdateLayout();
                Flush();
                page.Settings.SelectedCategory.Should().Be(SettingsCategory.BackupMaintenance);
                page.View.BackupMaintenancePanel.IsVisible.Should().BeTrue();
                page.View.HealthScanSection.ActualHeight.Should().BeGreaterThan(0);
                page.View.ManifestBackupSection.ActualHeight.Should().BeGreaterThan(0);
                page.View.BackupsSection.ActualHeight.Should().BeGreaterThan(0);
                HasButtonFor(page.View, page.HealthScan.RunManualScanCommand).Should().BeTrue();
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

    // ── 1.10.2: General + Install & Network redesign ─────────────────────────

    private static string HubcapTimestamp(TimeSpan fromNow) =>
        // Hubcap's wire shape: no offset, microseconds (see HubcapKeyExpiry).
        DateTime.UtcNow.Add(fromNow).ToString("yyyy-MM-ddTHH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(560)]
    [InlineData(1068)]
    public void Hubcap_card_shows_state_days_left_validity_quota_and_the_add_replace_flow(int width)
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                var vm = page.Settings;
                var card = page.View.HubcapSection;
                window = Offscreen(page.View, width, 900);
                window.Show();
                void Settle() { window.UpdateLayout(); Flush(); }
                Settle();

                // No key: the pill says so, the paste box is open, nothing about days or quota.
                vm.HubcapState.Should().Be(HubcapKeyState.NoKey);
                card.HubcapStatusText.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_Status_NoKey);
                card.HubcapKeyBox.IsVisible.Should().BeTrue("a first key is pasted straight into the card");
                card.HubcapDaysPill.IsVisible.Should().BeFalse();
                card.HubcapUsageBar.IsVisible.Should().BeFalse();
                HasButtonFor(card, vm.ValidateAndSaveHubcapKeyCommand).Should().BeTrue();

                // Configured, stats pending: "checking", the paste box folds away, the quota bar waits.
                vm.HubcapIsKeyConfigured = true;
                Settle();
                vm.HubcapState.Should().Be(HubcapKeyState.Checking);
                card.HubcapKeyBox.IsVisible.Should().BeFalse("a saved key is never shown back");
                card.HubcapUsageBar.IsIndeterminate.Should().BeTrue();

                // Two and a half days left: expiring soon, "2 days left", the exact date, 7 / 25 today.
                var soon = HubcapTimestamp(TimeSpan.FromDays(2.5));
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 7, DailyLimit = 25, ApiKeyExpiresAt = soon };
                Settle();
                string expiresOn = LuaToolsGui.Models.HubcapKeyExpiry.Evaluate(soon, DateTimeOffset.UtcNow)!.Value.ExpiresOn;
                vm.HubcapState.Should().Be(HubcapKeyState.ExpiringSoon);
                card.HubcapStatusText.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_Status_ExpiringSoon);
                ((SolidColorBrush)card.HubcapStatusText.Foreground).Color
                    .Should().Be(((SolidColorBrush)Application.Current.TryFindResource("WarningBrush")).Color);
                card.HubcapDaysText.Text.Should().Be(string.Format(LuaToolsGui.Resources.Strings.Settings_Hubcap_DaysLeft, 2));
                card.HubcapValidUntil.Text.Should().Contain(expiresOn);
                card.HubcapUsageText.Text.Should().Be(string.Format(LuaToolsGui.Resources.Strings.Settings_Hubcap_UsageToday, 7, 25));
                card.HubcapUsageBar.Value.Should().BeApproximately(7 / 25.0, 0.0001);
                vm.HubcapExpiryWarning.Should().NotBeNull("the warning banner stays inside the card");

                // Every pill and action stays inside the card at this width.
                foreach (FrameworkElement e in new FrameworkElement[] { card.HubcapStatusPill, card.HubcapDaysPill, card.HubcapUsageText })
                    e.TranslatePoint(new Point(e.ActualWidth, 0), card.HubcapCard).X
                        .Should().BeLessThanOrEqualTo(card.HubcapCard.ActualWidth + 1, $"{e.Name} must not clip at {width} px");
                foreach (var b in LogicalAll(card).OfType<Wpf.Ui.Controls.Button>().Where(b => b.IsVisible))
                    b.TranslatePoint(new Point(b.ActualWidth, 0), card.HubcapCard).X
                        .Should().BeLessThanOrEqualTo(card.HubcapCard.ActualWidth + 1, $"{b.Content} must not clip at {width} px");

                // Today, expired, and no date at all.
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 1, DailyLimit = 25, ApiKeyExpiresAt = HubcapTimestamp(TimeSpan.FromHours(6)) };
                vm.HubcapDaysLabel.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_ExpiresToday);
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 1, DailyLimit = 25, ApiKeyExpiresAt = HubcapTimestamp(TimeSpan.FromDays(1.5)) };
                vm.HubcapDaysLabel.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_OneDayLeft);
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 1, DailyLimit = 25, ApiKeyExpiresAt = HubcapTimestamp(TimeSpan.FromDays(-1.5)) };
                Settle();
                vm.HubcapState.Should().Be(HubcapKeyState.Expired);
                card.HubcapStatusText.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_Status_Expired);
                card.HubcapDaysText.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_Status_Expired);
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 1, DailyLimit = 25, ApiKeyExpiresAt = HubcapTimestamp(TimeSpan.FromDays(40.5)) };
                vm.HubcapState.Should().Be(HubcapKeyState.Active);
                vm.HubcapDaysLabel.Should().Be(string.Format(LuaToolsGui.Resources.Strings.Settings_Hubcap_DaysLeft, 40));
                vm.HubcapStats = new LuaToolsGui.Models.HubcapStats { DailyUsage = 1, DailyLimit = 25 };
                Settle();
                vm.HubcapState.Should().Be(HubcapKeyState.Active, "no expiry reported is not an alarm");
                card.HubcapDaysPill.IsVisible.Should().BeFalse();
                card.HubcapValidUntil.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_Hubcap_NoExpiry);

                // Replace: the paste box reopens beside the saved key, Cancel folds it again. Clear goes back to no key.
                HasButtonFor(card, vm.RefreshHubcapStatsCommand).Should().BeTrue();
                HasButtonFor(card, vm.ClearHubcapKeyCommand).Should().BeTrue();
                HasButtonFor(card, vm.BeginReplaceHubcapKeyCommand).Should().BeTrue();
                vm.BeginReplaceHubcapKeyCommand.Execute(null);
                Settle();
                card.HubcapKeyBox.IsVisible.Should().BeTrue();
                vm.HubcapState.Should().Be(HubcapKeyState.Active, "the saved key keeps working while a new one is typed");
                vm.CancelReplaceHubcapKeyCommand.Execute(null);
                Settle();
                card.HubcapKeyBox.IsVisible.Should().BeFalse();
                vm.BeginReplaceHubcapKeyCommand.Execute(null);
                vm.ClearHubcapKeyCommand.Execute(null);
                Settle();
                vm.IsReplacingHubcapKey.Should().BeFalse();
                vm.HubcapState.Should().Be(HubcapKeyState.NoKey);
                card.HubcapKeyBox.IsVisible.Should().BeTrue();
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
    public void Account_card_shows_the_Discord_session_or_a_clean_sign_in_call_to_action()
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var page = Build();
                var account = page.View.AccountSection;
                window = Offscreen(page.View, 560, 900);
                window.Show();
                window.UpdateLayout();
                Flush();

                account.GuestPanel.IsVisible.Should().BeTrue();
                account.SignedInPanel.IsVisible.Should().BeFalse();
                HasButtonFor(account, page.Settings.SignInCommand).Should().BeTrue();
                account.CodeBox.IsVisible.Should().BeTrue("the Discord /login code box stays on the guest card");

                page.Settings.IsGuest = false;
                page.Settings.DisplayName = "Tester";
                page.Settings.Email = "tester@example.invalid";
                window.UpdateLayout();
                Flush();

                account.SignedInPanel.IsVisible.Should().BeTrue();
                account.GuestPanel.IsVisible.Should().BeFalse();
                account.ConnectedBadge.IsVisible.Should().BeTrue();
                System.Windows.Automation.AutomationProperties.GetName(account.SessionDot)
                    .Should().Be(LuaToolsGui.Resources.Strings.Settings_Account_SessionActive);
                HasButtonFor(account, page.Settings.SignOutCommand).Should().BeTrue();
                var signOut = LogicalAll(account).OfType<Wpf.Ui.Controls.Button>().Single(b => ReferenceEquals(b.Command, page.Settings.SignOutCommand));
                signOut.TranslatePoint(new Point(signOut.ActualWidth, 0), account).X
                    .Should().BeLessThanOrEqualTo(account.ActualWidth + 1, "Sign out stays inside the card at 560 px");
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    [Fact]
    public void Language_options_carry_a_short_code_and_the_active_one_is_badged()
    {
        new LanguageOption("English", "en").Code.Should().Be("EN");
        new LanguageOption("Português (Brasil)", "pt-BR").Code.Should().Be("PT-BR");
        new LanguageOption("简体中文", "zh-Hans").Code.Should().Be("ZH-HANS");
        new LanguageOption(LuaToolsGui.Resources.Strings.Settings_Language_SystemDefault, null).Code
            .Should().Be(LuaToolsGui.Program.MatchOsLanguage(System.Globalization.CultureInfo.InstalledUICulture).ToUpperInvariant(),
                "System default shows the language the app actually resolves to");

        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var page = Build(s => s.Language = "pt-BR");
                window = Offscreen(page.View, 560, 900);
                window.Show();
                window.UpdateLayout();
                Flush();

                page.Settings.SelectedLanguage.Tag.Should().Be("pt-BR");
                var badge = (TextBlock)page.View.LanguageCodeBadge.Child;
                badge.Text.Should().Be("PT-BR");
                page.View.LanguagePicker.ItemTemplate.Should().NotBeNull("each item shows its native name and its code");
                System.Windows.Automation.AutomationProperties.GetName(page.View.LanguagePicker)
                    .Should().Be(LuaToolsGui.Resources.Strings.Settings_Language);
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }
    }

    [Theory]
    [InlineData(560)]
    [InlineData(1068)]
    public void Install_and_network_tab_FastFetch_off_DNS_cards_and_custom_save_folder_rows(int width)
    {
        string saveDir = Path.Combine(_root, "custom-saves", new string('x', 120));
        Directory.CreateDirectory(saveDir);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build(s => s.AddCustomSaveFolder(4_000, saveDir).Should().BeTrue());
                page.Settings.SelectedCategory = SettingsCategory.InstallNetwork;
                window = Offscreen(page.View, width, 900);
                window.Show();
                window.UpdateLayout();
                Flush();

                // FastFetch: off for a fresh profile, and the row says it is the default.
                page.Settings.FastFetch.Should().BeFalse();
                page.View.NetworkSection.FastFetchToggle.IsChecked.Should().BeFalse();
                page.View.NetworkSection.FastFetchDefaultPill.IsVisible.Should().BeTrue();

                // DNS: one card per mode, the saved one checked, a click persists and moves the check.
                var cards = VisualAll(page.View.NetworkSection.DnsModePicker).OfType<RadioButton>().ToList();
                cards.Should().HaveCount(3);
                cards.Count(c => c.IsChecked == true).Should().Be(1);
                cards[0].IsChecked.Should().BeTrue("Auto is the default");
                cards[2].Command!.Execute(cards[2].CommandParameter);
                window.UpdateLayout();
                Flush();
                page.Store.DnsMode.Should().Be(page.Settings.DnsModeOptions[2].Mode);
                cards[2].IsChecked.Should().BeTrue();
                cards[0].IsChecked.Should().BeFalse();
                foreach (var c in cards)
                {
                    System.Windows.Automation.AutomationProperties.GetName(c).Should().NotBeNullOrEmpty();
                    c.TranslatePoint(new Point(c.ActualWidth, 0), page.View.ContentHost).X
                        .Should().BeLessThanOrEqualTo(page.View.ContentHost.ActualWidth + 1, $"DNS card clips at {width} px");
                }

                // Custom save folders: one row card per folder, path trimmed with the full path in its tooltip.
                var steam = page.View.SteamSection;
                var steamPathBox = LogicalAll(steam).OfType<Wpf.Ui.Controls.TextBox>().First(b => b.Text == page.Settings.SteamPath);
                steamPathBox.ActualWidth.Should().BeGreaterThan(width * 0.6,
                    "the Steam path takes its own line; the actions wrap under it instead of squeezing it");
                steam.CustomSaveFoldersEmpty.IsVisible.Should().BeFalse();
                steam.CustomSaveFolderList.Items.Count.Should().Be(1);
                var path = VisualAll(steam.CustomSaveFolderList).OfType<TextBlock>().Single(t => t.Name == "CustomSaveFolderPath");
                path.TextTrimming.Should().Be(TextTrimming.CharacterEllipsis);
                path.ToolTip.Should().Be(Path.GetFullPath(saveDir));
                var remove = VisualAll(steam.CustomSaveFolderList).OfType<Wpf.Ui.Controls.Button>().Single();
                ReferenceEquals(remove.Command, page.Settings.RemoveCustomSaveFolderCommand).Should().BeTrue();
                remove.TranslatePoint(new Point(remove.ActualWidth, 0), page.View.ContentHost).X
                    .Should().BeLessThanOrEqualTo(page.View.ContentHost.ActualWidth + 1, $"Remove clips at {width} px");
                HasButtonFor(page.View, page.Settings.AddCustomSaveFolderCommand).Should().BeTrue();

                remove.Command!.Execute(remove.CommandParameter);
                window.UpdateLayout();
                Flush();
                steam.CustomSaveFolderList.Items.Count.Should().Be(0);
                steam.CustomSaveFoldersEmpty.IsVisible.Should().BeTrue();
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

    // ── 1.10.2: Backup & Maintenance redesign ────────────────────────────────

    /// <summary>The actions panel of a SettingsRowActionsStyle row, and the row's title/description column.</summary>
    private static (FrameworkElement Actions, FrameworkElement Text) RowParts(Grid row)
    {
        var style = Application.Current.FindResource("SettingsRowActionsStyle");
        var actions = row.Children.OfType<FrameworkElement>().Single(c => ReferenceEquals(c.Style, style));
        var text = row.Children.OfType<StackPanel>().First(c => c.Style is null && Grid.GetColumn(c) == 1 && Grid.GetRow(c) == 0);
        return (actions, text);
    }

    [Theory]
    [InlineData(560)]
    [InlineData(1068)]
    public void Backup_and_maintenance_tab_mode_cards_folder_rows_and_horizontal_action_rows(int width)
    {
        string vault = Path.Combine(_root, "vault", new string('v', 120));
        string source = Path.Combine(_root, "byos", new string('s', 120));
        Directory.CreateDirectory(vault);
        Directory.CreateDirectory(source);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build(s =>
                {
                    s.ManifestBackupMode = ManifestBackupMode.LocalFolder;
                    s.ManifestBackupFolder = vault;
                    s.CustomSourceDirectory = source;
                });
                page.Settings.SelectedCategory = SettingsCategory.BackupMaintenance;
                window = Offscreen(page.View, width, 1400);
                window.Show();
                void Settle() { window.UpdateLayout(); Flush(); }
                Settle();

                var section = page.View.ManifestBackupSection;
                var content = page.View.ContentHost;
                bool wide = section.ActualWidth >= 720;
                (width >= 1068).Should().Be(wide, $"a {width} px window puts the section at {section.ActualWidth} px");
                page.View.HealthScanSection.HealthCard.IsVisible.Should().BeTrue("the health card stays on top of the tab");

                // Header pill: the active mode, from memory.
                section.VaultModePillText.Text.Should().Be(page.Manifest.SelectedMode.Display);

                // Mode: one card per option, the saved one checked; a click persists and folds the folder rows away.
                var cards = VisualAll(section.VaultModePicker).OfType<RadioButton>().ToList();
                cards.Should().HaveCount(page.Manifest.ModeOptions.Length);
                cards.Count(c => c.IsChecked == true).Should().Be(1);
                var off = cards.Single(c => ((ManifestBackupModeOption)c.DataContext).Mode == ManifestBackupMode.Disabled);
                var folder = cards.Single(c => ((ManifestBackupModeOption)c.DataContext).Mode == ManifestBackupMode.LocalFolder);
                folder.IsChecked.Should().BeTrue("LocalFolder was saved");
                System.Windows.Automation.AutomationProperties.GetName(section.VaultModePicker)
                    .Should().Be(LuaToolsGui.Resources.Strings.Settings_ManifestBackup_Title);
                foreach (var c in cards)
                {
                    System.Windows.Automation.AutomationProperties.GetName(c).Should().NotBeNullOrEmpty();
                    c.TranslatePoint(new Point(c.ActualWidth, 0), content).X
                        .Should().BeLessThanOrEqualTo(content.ActualWidth + 1, $"mode card clips at {width} px");
                }
                off.Command!.Execute(off.CommandParameter);
                Settle();
                page.Store.ManifestBackupMode.Should().Be(ManifestBackupMode.Disabled);
                off.IsChecked.Should().BeTrue();
                folder.IsChecked.Should().BeFalse();
                section.VaultFolderRow.IsVisible.Should().BeFalse("the vault rows follow the mode");
                section.VaultModePillText.Text.Should().Be(LuaToolsGui.Resources.Strings.Settings_ManifestBackup_Mode_Off);
                folder.Command!.Execute(folder.CommandParameter);
                Settle();
                folder.IsChecked.Should().BeTrue();
                page.Store.ManifestBackupMode.Should().Be(ManifestBackupMode.LocalFolder);
                section.VaultFolderRow.IsVisible.Should().BeTrue();

                // Folder and BYOS paths: one trimmed line, the full path in the tooltip; Open only with a path.
                foreach (var (path, expected) in new[] { (section.VaultFolderPath, vault), (section.CustomSourcePath, source) })
                {
                    path.TextTrimming.Should().Be(TextTrimming.CharacterEllipsis);
                    path.Text.Should().Be(expected);
                    path.ToolTip.Should().Be(expected);
                }
                page.Manifest.OpenPathCommand.CanExecute("").Should().BeFalse();
                page.Manifest.OpenPathCommand.CanExecute(vault).Should().BeTrue();
                page.Manifest.OpenPathCommand.Execute("cmd"); // relative: refused before the shell sees it
                page.Manifest.OpenPathCommand.Execute(Path.Combine(_root, "missing")); // gone: opens nothing
                var openVault = LogicalAll(section.VaultFolderRow).OfType<Wpf.Ui.Controls.Button>()
                    .Single(b => ReferenceEquals(b.Command, page.Manifest.OpenPathCommand));
                openVault.ToolTip.Should().Be(vault, "the full path reaches a keyboard user through the focusable button");
                System.Windows.Automation.AutomationProperties.GetHelpText(openVault).Should().Be(vault);
                System.Windows.Automation.AutomationProperties.GetName(section.VaultFolderPath)
                    .Should().BeEmpty("the path TextBlock is announced by its own text");
                HasButtonFor(section, page.Manifest.OpenPathCommand).Should().BeTrue();
                HasButtonFor(section, page.Manifest.BrowseCustomSourceCommand).Should().BeTrue();

                // Every action row: actions beside the text when wide, under it when narrow; nothing clips.
                Grid[] rows =
                [
                    section.VaultFolderRow, section.LibraryRow, section.AuditRow, section.ExchangeRow, section.CustomSourceRow,
                    page.View.BackupsSection.ClearAppInfoRow, page.View.BackupsSection.BackupsRow,
                ];
                foreach (var row in rows)
                {
                    var (actions, text) = RowParts(row);
                    Grid.GetColumn(actions).Should().Be(wide ? 2 : 1, row.Name);
                    Grid.GetRow(actions).Should().Be(wide ? 0 : 1, row.Name);
                    if (wide)
                        actions.TranslatePoint(new Point(0, 0), row).X
                            .Should().BeGreaterThanOrEqualTo(text.TranslatePoint(new Point(text.ActualWidth, 0), row).X, row.Name);
                    else
                        text.ActualWidth.Should().BeGreaterThan(row.ActualWidth * 0.8, $"{row.Name} keeps its text width at {width} px");
                    foreach (var b in LogicalAll(actions).OfType<Wpf.Ui.Controls.Button>().Where(b => b.IsVisible))
                        b.TranslatePoint(new Point(b.ActualWidth, 0), content).X
                            .Should().BeLessThanOrEqualTo(content.ActualWidth + 1, $"{b.Content} clips at {width} px");
                }

                // Clear AppInfo keeps its contract: Caution, named, tooltip, wired.
                var clear = LogicalAll(page.View.BackupsSection.ClearAppInfoRow).OfType<Wpf.Ui.Controls.Button>()
                    .Single(b => ReferenceEquals(b.Command, page.Backups.ClearAppInfoCommand));
                clear.Appearance.Should().Be(Wpf.Ui.Controls.ControlAppearance.Caution);
                System.Windows.Automation.AutomationProperties.GetName(clear).Should().Be(LuaToolsGui.Resources.Strings.Settings_Btn_ClearAppInfo);
                clear.ToolTip.Should().Be(LuaToolsGui.Resources.Strings.Settings_ClearAppInfo_Tooltip);
                HasButtonFor(page.View.BackupsSection, page.Backups.RefreshCommand).Should().BeTrue();
                HasButtonFor(page.View.BackupsSection, page.Backups.DeleteOlderThan30DaysCommand).Should().BeTrue();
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

    [Theory]
    [InlineData("Views/SettingsManifestBackupSection.xaml", 560)]
    [InlineData("Views/SettingsManifestBackupSection.xaml", 1068)]
    [InlineData("Views/SettingsBackupsSection.xaml", 560)]
    [InlineData("Views/SettingsBackupsSection.xaml", 1068)]
    [InlineData("Views/SettingsAccountSection.xaml", 560)]
    [InlineData("Views/SettingsAccountSection.xaml", 1068)]
    [InlineData("Views/SettingsHubcapSection.xaml", 560)]
    [InlineData("Views/SettingsHubcapSection.xaml", 1068)]
    [InlineData("Views/SettingsNetworkSection.xaml", 560)]
    [InlineData("Views/SettingsNetworkSection.xaml", 1068)]
    [InlineData("Views/SettingsSteamSection.xaml", 560)]
    [InlineData("Views/SettingsSteamSection.xaml", 1068)]
    [InlineData("Views/SettingsHealthScanSection.xaml", 560)]
    [InlineData("Views/SettingsHealthScanSection.xaml", 1068)]
    [InlineData("Views/HealthScanOverlay.xaml", 560)]
    [InlineData("Views/HealthScanOverlay.xaml", 1068)]
    [InlineData("Views/SettingsView.xaml", 560)]
    [InlineData("Views/SettingsView.xaml", 1068)]
    public void The_redesigned_settings_sections_load_from_compiled_BAML_at_both_widths(string view, int width) =>
        host.On(_ =>
        {
            var compiled = CompiledBaml.LoadView(view);
            compiled.Measure(new Size(width, 1200));
            compiled.Arrange(new Rect(0, 0, width, 1200));
            compiled.DesiredSize.Height.Should().BeGreaterThan(0);
            compiled.DesiredSize.Width.Should().BeLessThanOrEqualTo(width);
        });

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
