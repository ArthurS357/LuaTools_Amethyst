using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.10.7 UI integration tests against compiled BAML: serialized Add overwrite overlays across two consecutive
/// games, and live Home/Manage view refreshes triggered by Depots Remove game without F5.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class Audit1107UiTests(ThemeHost host) : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-1107-ui-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private sealed class StubOfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class OfflinePluginService(
        SteamService steam,
        GithubProxy gh,
        CacheService cache,
        SettingsService settings,
        DownloadNotice notice)
        : PluginInstallerService(
            steam, gh, null!, cache, settings, notice, null!, null!, NullLogger<PluginInstallerService>.Instance)
    {
        public override Task<PluginStatus> GetStatusAsync(bool force = false, CancellationToken ct = default) =>
            Task.FromResult(new PluginStatus(
                FrontendInstalled: false,
                DllInstalled: false,
                DllMatches: false,
                InstalledTag: null,
                LatestTag: null,
                UpdateAvailable: false,
                MillenniumPresent: false,
                Offline: true,
                Port8080Busy: false,
                ActiveSource: AppConfig.DefaultPluginSource.Slug,
                Sources: []));
    }

    private static async Task Until(Func<bool> condition, string because)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > Timeout) throw new TimeoutException(because);
            await Task.Delay(20);
        }
    }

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

    private static void Pump(params Window?[] windows)
    {
        foreach (var w in windows)
            w?.UpdateLayout();

        for (int i = 0; i < 4; i++)
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

        foreach (var w in windows)
            w?.UpdateLayout();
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

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var node in Logical(child))
                yield return node;
    }

    private static string? BoundPath(DependencyObject obj, DependencyProperty dp) =>
        BindingOperations.GetBinding(obj, dp)?.Path?.Path;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddOverwriteOverlay_serializes_two_consecutive_games_with_distinct_titles_and_diffs_without_locking(
        bool confirmFirst)
    {
        string steamRoot = Path.Combine(_root, "steam");
        string stPlugIn = Path.Combine(steamRoot, "config", "stplug-in");
        Directory.CreateDirectory(stPlugIn);

        File.WriteAllText(Path.Combine(stPlugIn, "730.lua"), "addappid(730)\naddappid(731, 1, \"aa\")\n");
        File.WriteAllText(Path.Combine(stPlugIn, "440.lua"),
            "addappid(440)\naddappid(441, 1, \"cc\") -- Beta Legacy Pack\n");

        string stagedDirA = Path.Combine(_root, "staged-a");
        string stagedDirB = Path.Combine(_root, "staged-b");
        Directory.CreateDirectory(stagedDirA);
        Directory.CreateDirectory(stagedDirB);
        string stagedPathA = Path.Combine(stagedDirA, "730.lua");
        string stagedPathB = Path.Combine(stagedDirB, "440.lua");
        File.WriteAllText(stagedPathA,
            "addappid(730)\naddappid(731, 1, \"aa\")\naddappid(732, 1, \"bb\") -- Alpha Soundtrack DLC\n");
        File.WriteAllText(stagedPathB,
            "addappid(440)\naddappid(442, 1, \"dd\") -- Beta Expansion\n");

        using var handler = new StubOfflineHandler();
        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var steam = new SteamService(settings);
        var installer = new LuaInstaller(steam, settings, cache,
            new LuaVault(() => steam.StPlugInDir, Path.Combine(_root, "vault")));
        var appList = new SteamAppListCache(Path.Combine(_root, "applist.json"), handler);
        var appInfo = new SteamAppInfoCache(cache, handler, Path.Combine(_root, "details"));
        var depotInfo = new SteamDepotInfo(handler);
        var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);
        var vm = new DownloadViewModel(null!, null!, settings, null!, null!, installer, appList, appInfo, null!,
            depotInfo, null!, drop, cache, null!, null!);

        using var fileA = new DownloadedFile(stagedPathA, "730.lua");
        using var fileB = new DownloadedFile(stagedPathB, "440.lua");

        Window? window = null;
        FrameworkElement? overlay = null;
        var previousAnimations = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                overlay = CompiledBaml.LoadView("Views/AddOverwriteOverlay.xaml");
                overlay.DataContext = vm;
                window = Offscreen(overlay, 900, 700);
                window.Show();
                Pump(window);

                var root = Logical(overlay).OfType<Grid>().Single(g => g.Name == "Root");
                root.Visibility.Should().Be(Visibility.Collapsed);
            });

            var first = Task.Run(() => vm.ConfirmOverwriteAsync(fileA, 730, "Game Alpha", CancellationToken.None));
            await Until(() => host.On(_ => vm.IsConfirmingOverwrite && vm.ConfirmTitle.Contains("Game Alpha")),
                "first overwrite overlay must open with Game Alpha");

            var second = Task.Run(() => vm.ConfirmOverwriteAsync(fileB, 440, "Game Beta", CancellationToken.None));

            host.On(_ =>
            {
                Pump(window);
                var root = Logical(overlay!).OfType<Grid>().Single(g => g.Name == "Root");
                root.Visibility.Should().Be(Visibility.Visible);

                var titleBlock = Visual(root).OfType<TextBlock>()
                    .Single(t => BoundPath(t, TextBlock.TextProperty) == nameof(DownloadViewModel.ConfirmTitle));
                titleBlock.Text.Should().Be(string.Format(Strings.Add_Confirm_Replace, "Game Alpha"));

                var addedList = Visual(root).OfType<ItemsControl>()
                    .Single(ic => BoundPath(ic, ItemsControl.ItemsSourceProperty) == nameof(DownloadViewModel.DiffAdded));
                addedList.Items.Count.Should().Be(1);
                var addedTexts = Visual(addedList).OfType<TextBlock>().Select(t => t.Text).ToList();
                addedTexts.Should().Contain("Alpha Soundtrack DLC");
                addedTexts.Should().Contain(t => t.Contains("732"));

                var removedList = Visual(root).OfType<ItemsControl>()
                    .Single(ic => BoundPath(ic, ItemsControl.ItemsSourceProperty) == nameof(DownloadViewModel.DiffRemoved));
                removedList.Items.Count.Should().Be(0);
            });
            second.IsCompleted.Should().BeFalse("second download must wait while the first overlay is open");

            host.On(_ =>
            {
                string targetName = confirmFirst ? Strings.Confirm_Replace : Strings.Mode_Cancel;
                var button = Visual(overlay!).OfType<Wpf.Ui.Controls.Button>()
                    .Single(b => AutomationProperties.GetName(b) == targetName);
                button.Command!.Execute(button.CommandParameter);
                Pump(window);
            });

            (await first.WaitAsync(Timeout)).Should().Be(confirmFirst);

            await Until(() => host.On(_ => vm.IsConfirmingOverwrite && vm.ConfirmTitle.Contains("Game Beta")),
                "second overwrite overlay must appear after settling the first");

            host.On(_ =>
            {
                Pump(window);
                var root = Logical(overlay!).OfType<Grid>().Single(g => g.Name == "Root");
                root.Visibility.Should().Be(Visibility.Visible);

                var titleBlock = Visual(root).OfType<TextBlock>()
                    .Single(t => BoundPath(t, TextBlock.TextProperty) == nameof(DownloadViewModel.ConfirmTitle));
                titleBlock.Text.Should().Be(string.Format(Strings.Add_Confirm_Replace, "Game Beta"));
                titleBlock.Text.Should().NotContain("Game Alpha");

                var addedList = Visual(root).OfType<ItemsControl>()
                    .Single(ic => BoundPath(ic, ItemsControl.ItemsSourceProperty) == nameof(DownloadViewModel.DiffAdded));
                addedList.Items.Count.Should().Be(1);
                var addedTexts = Visual(addedList).OfType<TextBlock>().Select(t => t.Text).ToList();
                addedTexts.Should().Contain("Beta Expansion");
                addedTexts.Should().Contain(t => t.Contains("442"));
                addedTexts.Should().NotContain("Alpha Soundtrack DLC");

                var removedList = Visual(root).OfType<ItemsControl>()
                    .Single(ic => BoundPath(ic, ItemsControl.ItemsSourceProperty) == nameof(DownloadViewModel.DiffRemoved));
                removedList.Items.Count.Should().Be(1);
                var removedTexts = Visual(removedList).OfType<TextBlock>().Select(t => t.Text).ToList();
                removedTexts.Should().Contain("Beta Legacy Pack");
                removedTexts.Should().Contain(t => t.Contains("441"));

                string secondName = confirmFirst ? Strings.Mode_Cancel : Strings.Confirm_Replace;
                var button = Visual(overlay!).OfType<Wpf.Ui.Controls.Button>()
                    .Single(b => AutomationProperties.GetName(b) == secondName);
                button.Command!.Execute(button.CommandParameter);
                Pump(window);
            });

            (await second.WaitAsync(Timeout)).Should().Be(!confirmFirst);

            host.On(_ =>
            {
                Pump(window);
                vm.IsConfirmingOverwrite.Should().BeFalse();
                var root = Logical(overlay!).OfType<Grid>().Single(g => g.Name == "Root");
                root.Visibility.Should().Be(Visibility.Collapsed);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = previousAnimations;
            });
        }
    }

    [Fact]
    public async Task Depots_remove_game_fires_Removed_and_updates_Home_and_Manage_views_without_F5()
    {
        string steamRoot = Path.Combine(_root, "Steam");
        string plugDir = Path.Combine(steamRoot, "config", "stplug-in");
        string depotDir = Path.Combine(steamRoot, "depotcache");
        string commonDir = Path.Combine(steamRoot, "steamapps", "common");
        string backupDir = Path.Combine(_root, "BackupManifest");
        Directory.CreateDirectory(plugDir);
        Directory.CreateDirectory(depotDir);
        Directory.CreateDirectory(commonDir);
        Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps"));
        Directory.CreateDirectory(backupDir);

        File.WriteAllText(Path.Combine(plugDir, "400.lua"), "addappid(400)\n");
        File.WriteAllText(Path.Combine(plugDir, "620.lua"), "addappid(620)\n");

        var settings = new SettingsService(Path.Combine(_root, "settings"))
        {
            SteamPathOverride = steamRoot,
            ManifestBackupFolder = backupDir,
        };
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var steam = new SteamService(settings);
        var library = new SteamLibraryService(steam);
        var vault = new LuaVault(() => steam.StPlugInDir, Path.Combine(_root, "vault"));
        vault.SaveText(400, "addappid(400)\n-- saved preset", "Saved");

        using var handler = new StubOfflineHandler();
        var appList = new SteamAppListCache(Path.Combine(_root, "applist.json"), handler);
        var appInfo = new SteamAppInfoCache(cache, handler, Path.Combine(_root, "details"));
        var covers = new CoverCache(handler);
        var depotInfo = new SteamDepotInfo(handler);
        var gh = new GithubProxy(handler);
        var auth = new AuthService(handler, Path.Combine(_root, "auth.dat"));
        var toast = new ToastService();
        var insecureNotice = new InsecureTransportNotice(settings, toast);
        var api = new LuaToolsApiClient(auth, appInfo, covers, insecureNotice, settings);
        var hubcap = new HubcapService(handler, TimeSpan.FromSeconds(5));
        var installer = new LuaInstaller(steam, settings, cache, vault);
        var depotTool = new DepotDownloaderService(gh, steam, auth, cache, api, installer);
        using var backupSvc = new ManifestBackupService(settings, steam, installer, appList, toast);
        var queue = host.On(_ => new DownloadQueue(cache));
        var jobs = new ManifestJobFactory(api, hubcap, settings, installer, cache, covers, depotTool, toast, backupSvc);

        var cleanup = new GameCleanupService(
            () => steam.StPlugInDir,
            () => steam.DepotCacheDir,
            library,
            vault,
            cache,
            () => settings.ManifestBackupFolder,
            () => null,
            () => false,
            isAppBusy: static _ => false);

        var notice = new DownloadNotice();
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice, manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var plugin = new OfflinePluginService(steam, gh, cache, settings, notice);
        var amethyst = new AmethystToolService(steam, gh, notice, manifests, removal, unlocker);
        var updates = new UpdateService(settings);
        var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);

        var homeVm = new HomeViewModel(
            steam, auth, appList, appInfo, covers, drop,
            unlocker, plugin, amethyst, updates, toast, queue, backupSvc);
        var manageVm = new ManageViewModel(
            steam, appList, appInfo, covers, toast, settings,
            new SteamlessService(gh, library, depotInfo),
            new SteamGameLauncher(steam, library),
            library, vault, cleanup);
        var buildsVm = new BuildsViewModel(
            steam, vault, appList, appInfo, covers, depotInfo, depotTool, toast, settings,
            queue, jobs, cleanup, installer: installer);

        var removedIds = new List<long>();
        installer.Removed += removedIds.Add;

        Action<long>? appWiring = null;
        Window? homeWindow = null;
        Window? manageWindow = null;
        FrameworkElement? homeView = null;
        FrameworkElement? manageView = null;
        var previousAnimations = Motion.AnimationsEnabledProvider;

        try
        {
            appWiring = host.On(app => App.WireRemovedRefresh(installer, manageVm, homeVm, app.Dispatcher));

            await host.On(async _ =>
            {
                await homeVm.RefreshLibraryAsync();
                await manageVm.LoadAsync();
                manageVm.CancelBackgroundPrefetch();
                await manageVm.PrefetchTask;
                await buildsVm.LoadAsync();
                await manageVm.OpenDetailCommand.ExecuteAsync(manageVm.Items.Single(t => t.AppId == 400));
            });

            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                homeView = CompiledBaml.LoadView("Views/HomeView.xaml");
                homeView.DataContext = homeVm;
                manageView = CompiledBaml.LoadView("Views/ManageView.xaml");
                manageView.DataContext = manageVm;

                homeWindow = Offscreen(homeView, 1000, 700);
                manageWindow = Offscreen(manageView, 1000, 700);
                homeWindow.Show();
                manageWindow.Show();
                Pump(homeWindow, manageWindow);

                manageVm.IsDetailOpen.Should().BeTrue();
                HomeGameCountText(homeView).Should().Be("2");
                var (recentPanel, recentList) = HomeRecentSection(homeView);
                recentPanel.Visibility.Should().Be(Visibility.Visible);
                recentList.Items.Cast<LuaTileViewModel>().Select(t => t.AppId).Should().BeEquivalentTo([400L, 620L]);
                Visual(recentList).OfType<Grid>().Count(g => g.Name == "RecentCardHost" && g.IsVisible).Should().Be(2);

                var scroller = ManageTileScroller(manageView);
                scroller.Items.Cast<LuaTileViewModel>().Select(t => t.AppId).Should().BeEquivalentTo([400L, 620L]);
                Visual(scroller).OfType<Grid>().Count(g => g.Name == "TileRoot" && g.IsVisible).Should().Be(2);
            });

            host.On(_ =>
            {
                buildsVm.ConfirmRemoveGame = (_, _) => true;
                var tile400 = buildsVm.Items.Single(g => g.AppId == 400);
                buildsVm.RemoveGameCommand.Execute(tile400);
            });

            removedIds.Should().Equal(400L);

            await Until(() => host.On(_ =>
                homeVm.GameCount == 1
                && homeVm.Recent.Count == 1
                && !manageVm.IsLoading
                && !manageVm.IsDetailOpen
                && manageVm.TotalCount == 1
                && manageVm.GridItems is { Count: 1 }),
                "removing 400 in Depots must refresh Home and Manage automatically");

            host.On(_ =>
            {
                Pump(homeWindow, manageWindow);

                manageVm.SelectedTile.Should().BeNull();
                HomeGameCountText(homeView!).Should().Be("1");
                var (recentPanel, recentList) = HomeRecentSection(homeView!);
                recentPanel.Visibility.Should().Be(Visibility.Visible);
                recentList.Items.Cast<LuaTileViewModel>().Select(t => t.AppId).Should().Equal(620L);
                Visual(recentList).OfType<Grid>().Count(g => g.Name == "RecentCardHost" && g.IsVisible).Should().Be(1);

                var scroller = ManageTileScroller(manageView!);
                scroller.Items.Cast<LuaTileViewModel>().Select(t => t.AppId).Should().Equal(620L);
                Visual(scroller).OfType<Grid>()
                    .Where(g => g.Name == "TileRoot" && g.IsVisible)
                    .Select(g => ((LuaTileViewModel)g.DataContext).AppId)
                    .Should().Equal(620L);

                var tile620 = buildsVm.Items.Single(g => g.AppId == 620);
                buildsVm.RemoveGameCommand.Execute(tile620);
            });

            removedIds.Should().Equal(400L, 620L);

            await Until(() => host.On(_ =>
                homeVm.GameCount == 0
                && homeVm.Recent.Count == 0
                && !manageVm.IsLoading
                && manageVm.TotalCount == 0
                && manageVm.GridItems is { Count: 0 }),
                "removing the last game in Depots must empty Home and Manage without F5");

            host.On(_ =>
            {
                Pump(homeWindow, manageWindow);

                HomeGameCountText(homeView!).Should().Be("0");
                var (recentPanel, recentList) = HomeRecentSection(homeView!);
                recentPanel.Visibility.Should().Be(Visibility.Collapsed);
                recentList.Items.Count.Should().Be(0);

                var scroller = ManageTileScroller(manageView!);
                scroller.Items.Count.Should().Be(0);
                Visual(scroller).OfType<Grid>().Count(g => g.Name == "TileRoot" && g.IsVisible).Should().Be(0);
            });
        }
        finally
        {
            if (appWiring is not null)
                installer.Removed -= appWiring;
            await host.On(async _ =>
            {
                Pump(homeWindow, manageWindow);
                manageVm.CancelBackgroundPrefetch();
                await manageVm.PrefetchTask;
                homeVm.Dispose();
                homeWindow?.Close();
                manageWindow?.Close();
                Motion.AnimationsEnabledProvider = previousAnimations;
            });
        }
    }

    private static string HomeGameCountText(FrameworkElement homeView)
    {
        var card = Visual(homeView).OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == Strings.Home_LuasOnBoard);
        return Visual(card).OfType<TextBlock>()
            .Single(t => BoundPath(t, TextBlock.TextProperty) == nameof(HomeViewModel.GameCount))
            .Text;
    }

    private static (StackPanel Panel, ItemsControl List) HomeRecentSection(FrameworkElement homeView)
    {
        var list = Visual(homeView).OfType<ItemsControl>()
            .Single(ic => BoundPath(ic, ItemsControl.ItemsSourceProperty) == nameof(HomeViewModel.Recent));
        var panel = (StackPanel)VisualTreeHelper.GetParent(list);
        return (panel, list);
    }

    private static ItemsControl ManageTileScroller(FrameworkElement manageView) =>
        Visual(manageView)
            .OfType<ItemsControl>()
            .Single(i => i.Name == "TileScroller");
}
