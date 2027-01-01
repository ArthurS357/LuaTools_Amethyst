using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// CompiledBaml, ViewModel, shell shortcut, deep-link, active badge, state-preservation,
/// and overlay/Esc tests for the unified Games hub (<see cref="GamesHubView"/>).
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class GamesHubPanelUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-games-hub-tests", Guid.NewGuid().ToString("N"));

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri?.ToString() ?? "";
            if (url.Contains("featuredcategories", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"top_sellers":{"items":[]},"new_releases":{"items":[]}}"""),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class Harness : IDisposable
    {
        public SettingsService Settings { get; }
        public CacheService Cache { get; }
        public SteamService Steam { get; }
        public AuthService Auth { get; }
        public ToastService Toast { get; } = new();
        public DownloadQueue Queue { get; }
        public DownloadViewModel DownloadVm { get; }
        public DownloadsViewModel DownloadsVm { get; }
        public ManageViewModel ManageVm { get; }
        public GamesHubViewModel GamesVm { get; }
        public DownloadView DownloadView { get; }
        public DownloadsView DownloadsView { get; }
        public ManageView ManageView { get; }
        public VaultBrowserViewModel VaultVm { get; }
        public VaultView VaultView { get; }
        public GamesHubView GamesView { get; }
        public MainViewModel MainVm { get; }
        public OnboardingViewModel Onboarding { get; }
        public StubServiceProvider Services { get; }
        public ManifestBackupService Backups { get; }
        public string PlugDir { get; }

        public Harness(string root)
        {
            Directory.CreateDirectory(root);
            string steamRoot = Path.Combine(root, "Steam");
            PlugDir = Path.Combine(steamRoot, "config", "stplug-in");
            Directory.CreateDirectory(PlugDir);
            Directory.CreateDirectory(Path.Combine(steamRoot, "depotcache"));

            var handler = new StubHttpHandler();
            Settings = new SettingsService(Path.Combine(root, "settings"))
            {
                SteamPathOverride = steamRoot,
                MinimizeToTray = true,
            };
            Steam = new SteamService(Settings);
            Cache = new CacheService(Path.Combine(root, "cache"));
            var gh = new GithubProxy(handler);
            Auth = new AuthService(handler, Path.Combine(root, "auth.dat"));
            var appList = new SteamAppListCache(Path.Combine(root, "applist.json"), handler);
            var appInfo = new SteamAppInfoCache(Cache, handler, Path.Combine(root, "details"));
            var covers = new CoverCache(handler);
            var depotInfo = new SteamDepotInfo(handler);
            var insecure = new InsecureTransportNotice(Settings, Toast);
            var api = new LuaToolsApiClient(Auth, appInfo, covers, insecure, Settings);
            var hubcap = new HubcapService(handler, TimeSpan.FromSeconds(5));
            var vault = new LuaVault(() => Steam.StPlugInDir, Path.Combine(root, "vault"));
            var installer = new LuaInstaller(Steam, Settings, Cache, vault);
            var depotTool = new DepotDownloaderService(gh, Steam, Auth, Cache, api, installer);
            var library = new SteamLibraryService(Steam);
            var cleanup = new GameCleanupService(
                () => Steam.StPlugInDir, () => Steam.DepotCacheDir,
                library, vault, Cache, () => Settings.ManifestBackupFolder, () => null, () => false);
            Backups = new ManifestBackupService(Settings, Steam, installer, appList, Toast);
            Queue = new DownloadQueue(Cache);
            var jobs = new ManifestJobFactory(api, hubcap, Settings, installer, Cache, covers, depotTool, Toast, Backups);
            var hardware = new HardwareAppIdService(gh, Cache);
            var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);
            var steamless = new SteamlessService(gh, library, depotInfo);
            var launcher = new SteamGameLauncher(Steam, library);

            DownloadVm = new DownloadViewModel(
                api, hubcap, Settings, Auth, Toast, installer, appList, appInfo, covers,
                depotInfo, hardware, drop, Cache, Queue, jobs);
            DownloadsVm = new DownloadsViewModel(Queue, Toast, covers);
            ManageVm = new ManageViewModel(
                Steam, appList, appInfo, covers, Toast, Settings, steamless, launcher, library, vault, cleanup);
            GamesVm = new GamesHubViewModel(Queue, Settings);

            DownloadView = new DownloadView(DownloadVm);
            DownloadsView = new DownloadsView(DownloadsVm);
            ManageView = new ManageView(ManageVm);
            VaultVm = new VaultBrowserViewModel(Backups, installer, appList);
            VaultView = new VaultView(VaultVm);
            GamesView = new GamesHubView(GamesVm, DownloadView, DownloadsView, ManageView, VaultView);

            Onboarding = new OnboardingViewModel(Auth, Cache, Settings, null!, Steam, null!, Toast);
            MainVm = new MainViewModel(Auth, Steam, Onboarding, Settings, games: GamesVm);
            Services = new StubServiceProvider(GamesView, DownloadView, DownloadsView, ManageView);
        }

        public void Dispose()
        {
            GamesVm.Dispose();
            DownloadsVm.Dispose();
            ManageVm.CancelBackgroundPrefetch();
            Backups.Dispose();
        }
    }

    private sealed class StubServiceProvider(
        GamesHubView gamesView,
        DownloadView downloadView,
        DownloadsView downloadsView,
        ManageView manageView) : IServiceProvider
    {
        public UserControl Home { get; } = new();
        public UserControl Builds { get; } = new();
        public UserControl Fixes { get; } = new();
        public UserControl Extensions { get; } = new();
        public UserControl About { get; } = new();
        public UserControl Settings { get; } = new();

        public object? GetService(Type serviceType) =>
            serviceType == typeof(HomeView) ? Home
            : serviceType == typeof(GamesHubView) ? gamesView
            : serviceType == typeof(DownloadView) ? downloadView
            : serviceType == typeof(DownloadsView) ? downloadsView
            : serviceType == typeof(ManageView) ? manageView
            : serviceType == typeof(BuildsView) ? Builds
            : serviceType == typeof(FixesView) ? Fixes
            : serviceType == typeof(ExtensionsView) ? Extensions
            : serviceType == typeof(AboutView) ? About
            : serviceType == typeof(SettingsView) ? Settings
            : null;
    }

    [Fact]
    public void GamesHub_CompiledBaml_loads_measures_and_keeps_high_contrast_tab_bar_across_all_palettes()
    {
        Directory.CreateDirectory(_root);
        string viewsDir = Path.Combine(RepoRoot(), "src", "LuaToolsGui", "Views");
        string hubXaml = File.ReadAllText(Path.Combine(viewsDir, "GamesHubView.xaml"));
        hubXaml.Should().Contain("TabBarContainerStyle");
        hubXaml.Should().Contain("TabBarItemStyle");

        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var compiled = CompiledBaml.LoadView("Views/GamesHubView.xaml");
                compiled.Measure(new Size(960, 720));
                compiled.Arrange(new Rect(0, 0, 960, 720));
                compiled.DesiredSize.Height.Should().BeGreaterThan(0);

                h = new Harness(_root);
                window = Offscreen(h.GamesView, 960, 720);
                window.Show();
                Pump(window);

                RadioButton[] tabs = [h.GamesView.TabAdd, h.GamesView.TabManage, h.GamesView.TabDownloads, h.GamesView.TabVault];

                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    Pump(window);

                    var primaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextPrimaryBrush")).Color;
                    var secondaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextSecondaryBrush")).Color;
                    var baseBg = ((SolidColorBrush)Application.Current.TryFindResource("SurfaceBaseBrush")).Color;
                    var accent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;

                    Wcag.Contrast(primaryColor, baseBg).Should().BeGreaterThanOrEqualTo(4.5, $"active tab on {palette.Id}");
                    Wcag.Contrast(secondaryColor, baseBg).Should().BeGreaterThanOrEqualTo(4.5, $"inactive tab on {palette.Id}");
                    Wcag.Contrast(accent, baseBg).Should().BeGreaterThanOrEqualTo(3.0, $"tab underline on {palette.Id}");

                    foreach (var tab in tabs)
                    {
                        var expected = tab.IsChecked == true ? primaryColor : secondaryColor;
                        ((SolidColorBrush)tab.Foreground).Color.Should().Be(expected);
                        var label = VisualTreeHelpers.FindDescendant<TextBlock>(tab);
                        label.Should().NotBeNull();
                        ((SolidColorBrush)label!.Foreground).Color.Should().Be(expected);
                        var glyph = VisualTreeHelpers.FindDescendant<Wpf.Ui.Controls.SymbolIcon>(tab);
                        glyph.Should().NotBeNull();
                        ((SolidColorBrush)glyph!.Foreground).Color.Should().Be(expected);
                    }
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public async Task GamesHub_tabs_read_Add_Manage_Downloads_Vault_in_enum_visual_and_keyboard_order()
    {
        Enum.GetValues<GamesTab>().Should().Equal(GamesTab.Add, GamesTab.Manage, GamesTab.Downloads, GamesTab.Vault);

        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                window = Offscreen(h.GamesView, 960, 720);
                window.Show();
                Pump(window);

                var bar = (Panel)h.GamesView.TabAdd.Parent;
                bar.Children.Cast<RadioButton>().Select(t => t.Name)
                    .Should().Equal("TabAdd", "TabManage", "TabDownloads", "TabVault");
                double X(UIElement e) => e.TranslatePoint(new Point(0, 0), bar).X;
                X(h.GamesView.TabAdd).Should().BeLessThan(X(h.GamesView.TabManage));
                X(h.GamesView.TabManage).Should().BeLessThan(X(h.GamesView.TabDownloads));
                X(h.GamesView.TabDownloads).Should().BeLessThan(X(h.GamesView.TabVault));
                // Tab follows the tree order: no TabIndex may reorder it.
                bar.Children.Cast<RadioButton>().Should().OnlyContain(t => KeyboardNavigation.GetTabIndex(t) == int.MaxValue);
                h.GamesView.DownloadsCountBadge.IsDescendantOf(h.GamesView.TabDownloads).Should().BeTrue(
                    "the live badge stays on the Downloads tab, now the third one");

                var hosts = (Panel)h.GamesView.AddHost.Parent;
                hosts.Children.Cast<FrameworkElement>().Select(b => b.Name)
                    .Should().Equal("AddHost", "ManageHost", "DownloadsHost", "VaultHost");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_header_hides_to_one_line_gives_height_back_and_persists()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                h.GamesVm.IsHeaderCollapsed.Should().BeFalse("default: expanded");
                var shown = window = Offscreen(h.GamesView, 760, 560);
                shown.Show();
                Pump(shown);

                HubHeaderAssert.TogglesAndGivesBackHeight(
                    h.GamesView, "AddHost", $"{LuaToolsGui.Resources.Strings.Nav_Games} · {LuaToolsGui.Resources.Strings.Nav_Add}",
                    () => Pump(shown));

                h.GamesVm.ToggleHeaderCommand.Execute(null);
                h.GamesVm.SelectedTab = GamesTab.Downloads;
                h.GamesVm.CompactHeaderText.Should().Be(
                    $"{LuaToolsGui.Resources.Strings.Nav_Games} · {LuaToolsGui.Resources.Strings.Nav_Downloads}");

                // Hidden header = hidden tab badge: the strip names live downloads instead, on every tab.
                var games = LuaToolsGui.Resources.Strings.Nav_Games;
                var downloads = LuaToolsGui.Resources.Strings.Nav_Downloads;
                h.GamesVm.ActiveDownloadsCount = 3;
                h.GamesVm.CompactHeaderText.Should().Be($"{games} · {downloads} · 3");
                h.GamesVm.SelectedTab = GamesTab.Manage;
                h.GamesVm.CompactHeaderText.Should().Be($"{games} · {LuaToolsGui.Resources.Strings.Nav_Manage} · {downloads} · 3");
                Pump(shown);
                h.GamesView.CompactHeaderText.Text.Should().Be(h.GamesVm.CompactHeaderText);
                h.GamesVm.ActiveDownloadsCount = 0;
                h.GamesVm.CompactHeaderText.Should().Be($"{games} · {LuaToolsGui.Resources.Strings.Nav_Manage}");

                var reread = new SettingsService(Path.Combine(_root, "settings"));
                reread.GamesHeaderCollapsed.Should().BeTrue("the choice survives a restart");
                reread.ExtensionsHeaderCollapsed.Should().BeFalse("each hub keeps its own choice");
                new GamesHubViewModel(null, reread).IsHeaderCollapsed.Should().BeTrue();

                h.GamesVm.ToggleHeaderCommand.Execute(null);
                new SettingsService(Path.Combine(_root, "settings")).GamesHeaderCollapsed.Should().BeFalse();
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Manage_load_asked_for_during_a_scan_joins_it_and_runs_one_more_pass()
    {
        Directory.CreateDirectory(_root);
        Harness? h = null;
        try
        {
            h = host.On(_ => new Harness(_root));
            File.WriteAllText(Path.Combine(h.PlugDir, "480.lua"), "addappid(480)\n");
            int passes = 0;
            h.ManageVm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ManageViewModel.IsLoading) && h.ManageVm.IsLoading) passes++;
            };

            await host.On(async _ =>
            {
                var first = h.ManageVm.LoadAsync();
                first.IsCompleted.Should().BeFalse("the scan reads the folder off the UI thread");
                // An install lands while the scan runs (LuaInstaller.Installed -> LoadAsync): the running scan may
                // already have listed the folder, so the joined call must not settle for its result.
                File.WriteAllText(Path.Combine(h.PlugDir, "620.lua"), "addappid(620)\n");
                var second = h.ManageVm.LoadAsync();
                second.Should().BeSameAs(first, "a call during a scan joins it instead of starting a parallel one");
                await second;
            });

            passes.Should().Be(2, "the joined call asked for exactly one more pass");
            h.ManageVm.TotalCount.Should().Be(2, "the game installed mid-scan is in the library the caller awaited");
            h.ManageVm.IsLoading.Should().BeFalse();

            await host.On(_ => h.ManageVm.LoadAsync());
            passes.Should().Be(3, "a later call starts a fresh scan, not a stale extra pass");

            await host.On(async _ =>
            {
                var running = h.ManageVm.LoadAsync();
                var shown = h.ManageVm.LoadAsync(rescanIfRunning: false);
                shown.Should().BeSameAs(running);
                await shown;
            });
            passes.Should().Be(4, "a page being shown joins the scan without asking for another pass");
        }
        finally
        {
            host.On(_ => h?.Dispose());
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Manage_rescans_on_tab_switch_but_not_when_the_window_comes_back_from_the_tray()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        int passes = 0;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                File.WriteAllText(Path.Combine(h.PlugDir, "480.lua"), "addappid(480)\n");
                var harness = h;
                h.ManageVm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ManageViewModel.IsLoading) && harness.ManageVm.IsLoading) passes++;
                };
                h.GamesVm.SelectedTab = GamesTab.Manage;
                window = Offscreen(h.GamesView, 960, 720);
                window.Show();
                Pump(window);
            });
            await WaitUntilAsync(() => host.On(_ => !h!.ManageVm.IsLoading && h.ManageVm.TotalCount == 1));
            passes.Should().Be(1, "the first show scans once");

            host.On(_ =>
            {
                // Close-to-tray hides the window and restoring shows it again: neither may re-scan (and so wipe
                // the selection and page the user left the library on).
                window!.Hide();
                Pump(window);
                window.Show();
                Pump(window);
            });
            passes.Should().Be(1, "a tray restore keeps the library as it was");

            host.On(_ =>
            {
                h!.GamesVm.SelectedTab = GamesTab.Add;
                Pump(window!);
                h.GamesVm.SelectedTab = GamesTab.Manage;
                Pump(window!);
            });
            await WaitUntilAsync(() => host.On(_ => !h!.ManageVm.IsLoading));
            passes.Should().Be(2, "opening the Manage tab again re-scans stplug-in");
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Vault_selected_before_the_hub_loads_reads_the_vault_on_first_show()
    {
        // Final audit 1.11.0: Ctrl+P > Vault sets the tab before the hub is in the tree, so the tab-switch
        // refresh skips; without VaultView's own Loaded the tab claimed the vault was not configured.
        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                string backupDir = Path.Combine(_root, "vault-backup");
                Directory.CreateDirectory(backupDir);
                h.Settings.ManifestBackupFolder = backupDir;
                h.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
                h.GamesVm.SelectedTab = GamesTab.Vault;
                window = Offscreen(h.GamesView, 960, 720);
                window.Show();
                Pump(window);
            });
            await WaitUntilAsync(() => host.On(_ => !h!.VaultVm.IsLoading && h.VaultVm.IsConfigured));
            host.On(_ => h!.VaultVm.ShowNotConfigured.Should().BeFalse());
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_switching_tabs_preserves_in_memory_state_across_all_three_sub_panels()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                window = Offscreen(h.GamesView, 1000, 720);
                window.Show();
                Pump(window);

                h.GamesVm.SelectedTab.Should().Be(GamesTab.Add);
                h.GamesView.AddHost.IsVisible.Should().BeTrue();
                h.GamesView.DownloadsHost.IsVisible.Should().BeFalse();
                h.GamesView.ManageHost.IsVisible.Should().BeFalse();

                // Populate Add state
                h.DownloadVm.SearchText = "portal";

                // Switch to Manage and populate state
                h.GamesView.TabManage.IsChecked = true;
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Manage);
                h.GamesView.ManageHost.IsVisible.Should().BeTrue();
                h.GamesView.AddHost.IsVisible.Should().BeFalse();

                h.ManageVm.SearchText = "elden";
                h.ManageVm.SelectedType = "Game";
                h.ManageVm.ViewMode = LibraryViewMode.List;

                // Switch to Downloads
                h.GamesView.TabDownloads.IsChecked = true;
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Downloads);
                h.GamesView.DownloadsHost.IsVisible.Should().BeTrue();
                h.GamesView.ManageHost.IsVisible.Should().BeFalse();

                // Switch back to Add and then Manage: all in-memory state stays intact
                h.GamesView.TabAdd.IsChecked = true;
                Pump(window);
                h.DownloadVm.SearchText.Should().Be("portal");

                h.GamesView.TabManage.IsChecked = true;
                Pump(window);
                h.ManageVm.SearchText.Should().Be("elden");
                h.ManageVm.SelectedType.Should().Be("Game");
                h.ManageVm.ViewMode.Should().Be(LibraryViewMode.List);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_downloads_badge_tracks_active_downloads_and_clears_when_done()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string dummy = Path.Combine(_root, "payload.bin");
        File.WriteAllBytes(dummy, [1, 2, 3, 4]);

        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                window = Offscreen(h.GamesView, 960, 720);
                window.Show();
                Pump(window);

                h.GamesVm.HasActiveDownloads.Should().BeFalse();
                h.GamesVm.ActiveDownloadsCount.Should().Be(0);
                h.GamesView.DownloadsCountBadge.IsVisible.Should().BeFalse();
                h.GamesVm.DownloadsTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Downloads);
            });

            await h!.Queue.StartAsync(CancellationToken.None);

            host.On(_ =>
            {
                h.Queue.Enqueue(new DownloadJob(
                    DownloadKind.Manifest, "manifest:400", 400, "Portal", "Source", null,
                    async (_, _, ct) => { await gate1.Task.WaitAsync(ct); return new DownloadedFile(dummy, "400.bin"); },
                    (_, _, _) => Task.FromResult(new JobResult(true, "Installed"))));

                h.Queue.Enqueue(new DownloadJob(
                    DownloadKind.Manifest, "manifest:620", 620, "Portal 2", "Source", null,
                    async (_, _, ct) => { await gate2.Task.WaitAsync(ct); return new DownloadedFile(dummy, "620.bin"); },
                    (_, _, _) => Task.FromResult(new JobResult(true, "Installed"))));

                Pump(window!);

                h.GamesVm.ActiveDownloadsCount.Should().Be(2);
                h.GamesVm.HasActiveDownloads.Should().BeTrue();
                h.GamesVm.ActiveDownloadsBadgeText.Should().Be("2");
                h.GamesView.DownloadsCountBadge.IsVisible.Should().BeTrue();
                h.GamesView.DownloadsCountText.Text.Should().Be("2");
                h.GamesVm.DownloadsTabLabel.Should().Be($"{LuaToolsGui.Resources.Strings.Nav_Downloads} · 2");
                h.GamesVm.GamesNavLabel.Should().Be($"{LuaToolsGui.Resources.Strings.Nav_Games} · 2");
            });

            gate1.SetResult();
            await WaitUntilAsync(() => host.On(_ => h.GamesVm.ActiveDownloadsCount == 1));
            host.On(_ =>
            {
                Pump(window!);
                h.GamesView.DownloadsCountText.Text.Should().Be("1");
            });

            gate2.SetResult();
            await WaitUntilAsync(() => host.On(_ => h.GamesVm.ActiveDownloadsCount == 0));
            host.On(_ =>
            {
                Pump(window!);
                h.GamesVm.HasActiveDownloads.Should().BeFalse();
                h.GamesView.DownloadsCountBadge.IsVisible.Should().BeFalse();
                h.GamesVm.DownloadsTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Downloads);

                // Verify 99+ cap formatting directly on the ViewModel
                h.GamesVm.ActiveDownloadsCount = 120;
                h.GamesVm.ActiveDownloadsBadgeText.Should().Be("99+");
                h.GamesVm.ActiveDownloadsCount = 0;
            });
        }
        finally
        {
            gate1.TrySetResult();
            gate2.TrySetResult();
            host.On(_ =>
            {
                window?.Close();
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_MainWindow_navigation_and_callbacks_select_matching_tab_and_open_manage_detail()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                File.WriteAllText(Path.Combine(h.PlugDir, "400.lua"), "addappid(400)\n");

                // Wire the exact redirection callbacks App.xaml.cs sets up.
                h.DownloadVm.NavigateToAdd = () => window!.NavigateToAdd();
                h.DownloadVm.NavigateToDownloads = () => window!.NavigateToDownloads();
                h.ManageVm.NavigateToAdd = appId => { window!.NavigateToAdd(); h.DownloadVm.SeedSearch(appId); };

                window = MakeShellWindow(h);
                window.Show();
                Pump(window);

                // NavigateToDownloads switches to GamesHubView on Downloads tab.
                window.NavigateToDownloads();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(GamesHubView));
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Downloads);
                h.GamesView.DownloadsHost.IsVisible.Should().BeTrue();

                // NavigateToAdd switches to GamesHubView on Add tab.
                window.NavigateToAdd();
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Add);
                h.GamesView.AddHost.IsVisible.Should().BeTrue();

                // DownloadViewModel.OpenDownloadsCommand redirects to Downloads tab.
                h.DownloadVm.OpenDownloadsCommand.Execute(null);
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Downloads);

                // ManageViewModel.NavigateToAdd switches to Add tab and seeds search.
                h.ManageVm.NavigateToAdd!(400);
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Add);
                h.DownloadVm.SearchText.Should().Be("400");
            });

            // NavigateToManage + OpenDetailForAppIdAsync coalesces with IsVisibleChanged LoadAsync and opens detail flyout.
            await host.On(async _ =>
            {
                window!.NavigateToManage();
                await h!.ManageVm.OpenDetailForAppIdAsync(400);
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Manage);
                h.GamesView.ManageHost.IsVisible.Should().BeTrue();
                h.ManageVm.IsDetailOpen.Should().BeTrue();
                h.ManageVm.SelectedTile!.AppId.Should().Be(400);
            });
        }
        finally
        {
            host.On(_ =>
            {
                CloseForReal(window);
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_CtrlK_and_Refresh_route_to_the_active_sub_panel()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                window = MakeShellWindow(h);
                window.Show();
                Pump(window);

                // Navigate to Games (Add tab): Ctrl+K focuses DownloadView.SearchBox, F5/Ctrl+R is a no-op.
                window.HandleShellShortcut(Key.D2, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Add);
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                h.DownloadView.SearchBox.IsKeyboardFocusWithin.Should().BeTrue();
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse("Add has no page-level refresh");

                // Switch to Manage tab: Ctrl+K focuses ManageView.SearchBox, F5 refreshes Manage.
                h.GamesVm.SelectedTab = GamesTab.Manage;
                Pump(window);
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                h.ManageView.SearchBox.IsKeyboardFocusWithin.Should().BeTrue();
                // The tab switch started a library scan on the thread pool, and Refresh stays disabled until it ends.
                SpinWait.SpinUntil(() => { Pump(window); return !h.ManageVm.IsLoading; }, TimeSpan.FromSeconds(10))
                    .Should().BeTrue("the library scan must finish");
                h.GamesView.TryRefresh().Should().BeTrue();

                // Switch to Downloads tab: F5 refreshes Downloads; Ctrl+K switches to Add and focuses Add SearchBox.
                h.GamesVm.SelectedTab = GamesTab.Downloads;
                Pump(window);
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeTrue();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                h.GamesVm.SelectedTab.Should().Be(GamesTab.Add);
                h.DownloadView.SearchBox.IsKeyboardFocusWithin.Should().BeTrue();
            });
        }
        finally
        {
            host.On(_ =>
            {
                CloseForReal(window);
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task GamesHub_overlays_and_flyout_block_shell_shortcuts_and_close_on_Escape()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        Harness? h = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                h = new Harness(_root);
                window = MakeShellWindow(h);
                window.Show();
                Pump(window);

                // 1. AddOverwriteOverlay inside Add tab
                window.NavigateToAdd();
                Pump(window);
                h.DownloadVm.IsConfirmingOverwrite = true;
                Pump(window);

                window.HasAnyOpenInPageOverlay().Should().BeTrue("AddOverwriteOverlay paints ScrimBrush");
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse();

                // Focus on hub TabAdd and press Esc: hub forwards Esc to close the overwrite overlay.
                h.GamesView.TabAdd.Focus();
                Pump(window);
                RaiseEscape(h.GamesView).Should().BeTrue();
                Pump(window);
                h.DownloadVm.IsConfirmingOverwrite.Should().BeFalse();
                window.HasAnyOpenInPageOverlay().Should().BeFalse();

                // 2. ManageDetailFlyout inside Manage tab
                window.NavigateToManage();
                Pump(window);
                h.ManageVm.SelectedTile = new LuaTileViewModel(400, "400.lua", DateTime.UtcNow, "Portal", false);
                Pump(window);

                window.HasAnyOpenInPageOverlay().Should().BeTrue("ManageDetailFlyout paints ScrimSoftBrush");
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeFalse();

                // Focus on hub TabManage and press Esc: hub forwards Esc to close the flyout.
                h.GamesView.TabManage.Focus();
                Pump(window);
                RaiseEscape(h.GamesView).Should().BeTrue();
                Pump(window);
                h.ManageVm.IsDetailOpen.Should().BeFalse();
                window.HasAnyOpenInPageOverlay().Should().BeFalse();

                // Once closed, shell shortcuts work again.
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(HomeView));
            });
        }
        finally
        {
            host.On(_ =>
            {
                CloseForReal(window);
                h?.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            if (h is not null) await h.Queue.StopAsync(CancellationToken.None);
        }
    }

    private static MainWindow MakeShellWindow(Harness h) => new(h.MainVm, h.Services, h.Settings, h.Steam)
    {
        Width = 1080,
        Height = 720,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
    };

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

    private static bool RaiseEscape(UIElement target)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(args);
        return args.Handled;
    }

    private static void Pump(Window window)
    {
        for (int i = 0; i < 5; i++)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
        }
    }

    private async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "timed out waiting for async condition");
            await Task.Delay(15);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }

    private static void CloseForReal(MainWindow? window)
    {
        if (window is null) return;
        if (typeof(MainWindow).GetField("_tray", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(window) is IDisposable tray)
            tray.Dispose();
        if (Delegate.CreateDelegate(typeof(CancelEventHandler), window,
                "OnWindowClosing", ignoreCase: false, throwOnBindFailure: false)
            is CancelEventHandler closeToTray)
            window.Closing -= closeToTray;
        window.Close();
    }
}
