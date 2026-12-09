using System.ComponentModel;
using System.Globalization;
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
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Runtime UI, virtualization, CoverCache missing-cover memoization, dark confirm dialog wiring,
/// GPU motion reduced-motion, live palette switching, and keyboard UX tests covering Home, Add,
/// Plugin, About, and Mode panels.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed partial class HomeAddAndPanelsUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-home-add-panels-tests", Guid.NewGuid().ToString("N"));

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        public int CoverRequests;
        public byte[]? CoverBytes { get; set; }
        public string DetailsJson { get; set; } = "{}";
        public string FeaturedJson { get; set; } = """{"top_sellers":{"items":[]},"new_releases":{"items":[]}}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri?.ToString() ?? "";
            if (url.Contains("covers.invalid", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref CoverRequests);
                if (CoverBytes is { } bytes)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(bytes),
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            if (url.Contains("featuredcategories", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(FeaturedJson),
                });
            }
            if (url.Contains("appdetails", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(DetailsJson),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class FakePluginService(
        SteamService steam,
        GithubProxy gh,
        CacheService cache,
        SettingsService settings,
        DownloadNotice notice)
        : PluginInstallerService(
            steam, gh, null!, cache, settings, notice, null!, null!, NullLogger<PluginInstallerService>.Instance)
    {
        public Func<Task<PluginStatus>>? StatusProvider { get; set; }
        public int InstallCalls { get; private set; }

        public override Task<PluginStatus> GetStatusAsync(bool force = false, CancellationToken ct = default) =>
            StatusProvider is not null
                ? StatusProvider()
                : Task.FromResult(new PluginStatus(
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

        public override Task<(bool ok, string? error)> InstallAsync(
            IProgress<double?>? progress, CancellationToken ct = default)
        {
            InstallCalls++;
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private sealed class TestEnv
    {
        public string Root { get; }
        public string SteamRoot { get; }
        public string PlugDir { get; }
        public string BackupDir { get; }
        public StubHttpHandler Handler { get; } = new();
        public SettingsService Settings { get; }
        public CacheService Cache { get; }
        public SteamService Steam { get; }
        public AuthService Auth { get; }
        public SteamAppListCache AppList { get; }
        public SteamAppInfoCache AppInfo { get; }
        public CoverCache Covers { get; }
        public ToastService Toast { get; } = new();
        public GithubProxy Gh { get; }
        public DownloadNotice Notice { get; }
        public UnlockerService Unlocker { get; }
        public InstallManifestService Manifests { get; }
        public PluginRemovalService Removal { get; }
        public FakePluginService Plugin { get; }
        public AmethystToolService Amethyst { get; }
        public UpdateService Updates { get; }
        public DownloadQueue Queue { get; }
        public LuaToolsApiClient Api { get; }
        public HubcapService Hubcap { get; }
        public HardwareAppIdService Hardware { get; }
        public SteamDepotInfo DepotInfo { get; }
        public LuaInstaller Installer { get; }
        public ManifestJobFactory Jobs { get; }
        public ManifestBackupService Backup { get; }

        public TestEnv(string root, ThemeHost host)
        {
            Root = root;
            SteamRoot = Path.Combine(root, "Steam");
            PlugDir = Path.Combine(SteamRoot, "config", "stplug-in");
            BackupDir = Path.Combine(root, "ManifestBackups");
            string settingsDir = Path.Combine(root, "settings");
            string detailsDir = Path.Combine(root, "details");
            string cacheDir = Path.Combine(root, "cache");

            Directory.CreateDirectory(PlugDir);
            Directory.CreateDirectory(Path.Combine(SteamRoot, "steamapps"));
            Directory.CreateDirectory(BackupDir);
            Directory.CreateDirectory(settingsDir);
            Directory.CreateDirectory(detailsDir);
            Directory.CreateDirectory(cacheDir);

            Settings = new SettingsService(settingsDir) { SteamPathOverride = SteamRoot };
            Cache = new CacheService(cacheDir);
            Steam = new SteamService(Settings);
            AppList = new SteamAppListCache(Path.Combine(root, "applist.json"), Handler);
            AppInfo = new SteamAppInfoCache(Cache, Handler, detailsDir);
            Covers = new CoverCache(Handler);
            DepotInfo = new SteamDepotInfo(Handler);
            Gh = new GithubProxy(Handler);
            Auth = new AuthService(Handler, Path.Combine(root, "auth.dat"));
            Notice = new DownloadNotice();
            var insecureNotice = new InsecureTransportNotice(Settings, Toast);
            Api = new LuaToolsApiClient(Auth, AppInfo, Covers, insecureNotice, Settings);
            typeof(LuaToolsApiClient).GetField("_http", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(Api, new HttpClient(Handler));
            Hubcap = new HubcapService(Handler, TimeSpan.FromSeconds(5));
            var vault = new LuaVault(() => Steam.StPlugInDir, Path.Combine(root, "vault"));
            Installer = new LuaInstaller(Steam, Settings, Cache, vault);
            var depotTool = new DepotDownloaderService(Gh, Steam, Auth, Cache, Api, Installer);
            Backup = new ManifestBackupService(Settings, Steam, Installer, AppList, Toast);
            Queue = host.On(_ => new DownloadQueue(Cache));
            Jobs = new ManifestJobFactory(Api, Hubcap, Settings, Installer, Cache, Covers, depotTool, Toast, Backup);
            Hardware = new HardwareAppIdService(Gh, Cache);
            Manifests = new InstallManifestService(Path.Combine(root, "manifests"));
            Unlocker = new UnlockerService(Steam, Settings, Cache, Gh, Notice, Manifests);
            Removal = new PluginRemovalService(Steam, Manifests, Unlocker);
            Plugin = new FakePluginService(Steam, Gh, Cache, Settings, Notice);
            Amethyst = new AmethystToolService(Steam, Gh, Notice, Manifests, Removal, Unlocker);
            Updates = new UpdateService(Settings);
        }

        public HomeViewModel CreateHomeVm()
        {
            var drop = new DropInstallViewModel(Installer, AppList, AppInfo, DepotInfo);
            return new HomeViewModel(
                Steam, Auth, AppList, AppInfo, Covers, drop,
                Unlocker, Plugin, Amethyst, Updates, Toast, Queue, Backup);
        }

        public DownloadViewModel CreateDownloadVm(bool offline = false)
        {
            var drop = new DropInstallViewModel(Installer, AppList, AppInfo, DepotInfo);
            return new DownloadViewModel(
                Api, Hubcap, Settings, Auth, Toast, Installer,
                AppList, AppInfo, Covers, DepotInfo, Hardware, drop, Cache, Queue, Jobs, offline ? Backup : null);
        }
    }

    // ── 1. Home (HomeViewModel + HomeView) ───────────────────────────────────

    [Fact]
    public async Task HomeVm_LoadAsync_NeverBlocksOnPluginHttp_ReadsInMemoryMetrics_AndRoutesAllNavHooks()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var pluginGate = new TaskCompletionSource<PluginStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Plugin.StatusProvider = () => pluginGate.Task;

        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;

        File.WriteAllText(Path.Combine(env.PlugDir, "999991.lua"), "addappid(999991)\n");
        File.WriteAllText(Path.Combine(env.PlugDir, "999992.lua"), "addappid(999992)\n");

        var downloadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new DownloadJob(
            DownloadKind.Manifest, "manifest:999991", 999991, "Test 999991", "Source", "",
            async (_, _, ct) =>
            {
                await downloadGate.Task.WaitAsync(ct);
                throw new OperationCanceledException();
            },
            (_, _, _) => Task.FromResult(new JobResult(false, "noop")));

        var vm = env.CreateHomeVm();
        try
        {
            host.On(_ => env.Queue.Enqueue(job));

            // Must complete immediately while PluginInstallerService HTTP gate is still pending.
            await vm.LoadAsync().WaitAsync(Timeout);
            pluginGate.Task.IsCompleted.Should().BeFalse("Home LoadAsync must not wait on remote plugin HTTP");

            vm.GameCount.Should().Be(2);
            vm.Recent.Should().HaveCount(2);
            vm.ActiveDownloadsCount.Should().Be(1);
            vm.HasActiveDownloads.Should().BeTrue();
            vm.ManifestBackupEnabled.Should().BeTrue();
            vm.ManifestBackupStatus.Should().Be(Resources.Strings.Settings_ManifestBackup_Mode_Folder);

            var visited = new List<string>();
            vm.NavigateToAdd = () => visited.Add("add");
            vm.NavigateToManage = () => visited.Add("manage");
            vm.NavigateToDownloads = () => visited.Add("downloads");
            vm.NavigateToMode = () => visited.Add("mode");
            vm.NavigateToPlugin = () => visited.Add("plugin");
            vm.NavigateToSettings = category => visited.Add($"settings:{category}");
            vm.NavigateToAbout = () => visited.Add("about");

            vm.OpenAddCommand.Execute(null);
            vm.OpenManageCommand.Execute(null);
            vm.OpenDownloadsCommand.Execute(null);
            vm.OpenModeCommand.Execute(null);
            vm.OpenPluginCommand.Execute(null);
            vm.OpenSettingsCommand.Execute(null);
            vm.OpenSettingsCommand.Execute(SettingsCategory.BackupMaintenance);
            vm.OpenAboutCommand.Execute(null);

            visited.Should().Equal("add", "manage", "downloads", "mode", "plugin",
                "settings:", "settings:BackupMaintenance", "about");
        }
        finally
        {
            downloadGate.TrySetResult();
            pluginGate.TrySetResult(new PluginStatus(false, false, false, null, null, false, false, true, false));
            vm.Dispose();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task HomeVm_BackupFolderTheServiceRefuses_IsReportedOff()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        // ManifestBackupPolicy refuses a destination inside Steam: nothing is ever backed up there, so the
        // Home card must not claim the vault is on just because mode + folder are set.
        string insideSteam = Path.Combine(env.SteamRoot, "backups");
        Directory.CreateDirectory(insideSteam);
        env.Settings.ManifestBackupFolder = insideSteam;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        var vm = env.CreateHomeVm();
        try
        {
            await vm.LoadAsync().WaitAsync(Timeout);
            vm.ManifestBackupEnabled.Should().BeFalse("Home must follow ManifestBackupService's gate, not re-implement it");
            vm.ManifestBackupStatus.Should().Be(Resources.Strings.Settings_ManifestBackup_Mode_Off);
        }
        finally
        {
            vm.Dispose();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task HomeVm_InstallPlugin_ConfirmsViaConfirmRequest_NeverNativeMessageBox()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateHomeVm();
        try
        {
            // Fail closed when Confirm is unset.
            await vm.InstallPluginCommand.ExecuteAsync(null);
            env.Plugin.InstallCalls.Should().Be(0);

            // Fail closed when cancelled.
            vm.Confirm = _ => false;
            await vm.InstallPluginCommand.ExecuteAsync(null);
            env.Plugin.InstallCalls.Should().Be(0);

            // Proceeds when confirmed with non-danger restart request.
            ConfirmRequest? captured = null;
            vm.Confirm = req => { captured = req; return true; };
            await vm.InstallPluginCommand.ExecuteAsync(null);
            env.Plugin.InstallCalls.Should().Be(1);
            captured.Should().NotBeNull();
            captured!.IsDanger.Should().BeFalse();
            captured.Title.Should().Be(Resources.Strings.Plugin_Confirm_RestartCaption);
            captured.Body.Should().Be(Resources.Strings.Plugin_Confirm_RestartBody);

            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "ViewModels", "HomeViewModel.cs"));
            src.Should().NotContain("MessageBox.Show");
        }
        finally
        {
            vm.Dispose();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(560)]
    [InlineData(760)]
    public async Task HomeView_AtMinAndDesktopHeights_RendersScrollableDashboardAndResetsHover(int windowHeight)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateHomeVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var view = new HomeView(vm);
                window = MakeOffscreenWindow(view, width: 760, height: windowHeight);
                window.Show();
                window.UpdateLayout();
                Flush();

                view.ActualWidth.Should().BeGreaterThan(0);
                view.ActualHeight.Should().BeGreaterThan(0);
                view.ContentHost.Opacity.Should().Be(1);

                var tileButton = Descendant<Button>(view, b => ReferenceEquals(b.Command, vm.OpenManageCommand));
                var tileHost = Named<Grid>(tileButton, "TileHost");
                var overlay = Named<FrameworkElement>(tileHost, "HoverOverlay");
                overlay.Opacity.Should().Be(0);

                tileHost.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                overlay.Opacity.Should().Be(1);

                window.Content = null;
                Flush();
                overlay.Opacity.Should().Be(0, "unload must reset hover overlay");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            vm.Dispose();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 2. Add (DownloadViewModel + DownloadView + subcontrols) ──────────────

    [Fact]
    public async Task AddVm_ProtocolInstall_never_persists_FastFetch()
    {
        // 1.10.2: a luatools://install link used to set FastFetch = true, which saved it, so one click left
        // auto-download on for every later search. FastFetch is off by default; only the toggle turns it on.
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Handler.DetailsJson = "not json"; // details fail: the install stops before any download
        var vm = env.CreateDownloadVm();
        env.Settings.FastFetch.Should().BeFalse("FastFetch is off by default");

        string? outcome = null;
        await vm.ProtocolInstall(999_999_993, (message, _) => outcome = message);

        outcome.Should().NotBeNull("the silent variant always reports back");
        vm.FastFetch.Should().BeFalse("the protocol install auto-fetches for that run only");
        env.Settings.FastFetch.Should().BeFalse("a luatools:// link must not change the saved setting");
        new SettingsService(Path.Combine(_root, "settings")).FastFetch.Should().BeFalse("nothing was written to settings.json either");
    }

    [Fact]
    public async Task AddVm_ProtocolInstall_auto_downloads_that_install_only()
    {
        // The link still auto-picks a source (here none is downloadable: no Hubcap key, no availability
        // lookup), and the next manual Fetch is back to listing sources because FastFetch stays off.
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.EnableSourceAvailabilityChecks = false;
        env.Handler.DetailsJson = """{"999999993":{"success":true,"data":{"name":"Test Game","steam_appid":999999993,"type":"game","genres":[{"description":"Action"}]}}}""";
        var vm = env.CreateDownloadVm();

        string? outcome = null;
        await vm.ProtocolInstall(999_999_993, (message, _) => outcome = message);

        outcome.Should().Be(Resources.Strings.Add_FastFetch_NoSource, "the protocol install took the auto-download branch");
        vm.SourcesLoaded.Should().BeFalse();
        env.Settings.FastFetch.Should().BeFalse();

        await vm.FetchCommand.ExecuteAsync(null);

        vm.Error.Should().BeNull("a manual fetch after a protocol install does not auto-download");
        vm.SourcesLoaded.Should().BeTrue();
    }

    [Fact]
    public async Task AddVm_SearchAndFeaturedArt_DecodesInMemoryWithoutPersistingCapsulesOrMarkingMissing()
    {
        Directory.CreateDirectory(_root);
        // Never use a real Steam AppID (like 620) — CoverCache writes under per-user AppData.
        const long ImpossibleAppId = 999_999_991;
        const string CapsuleUrl = "https://covers.invalid/capsule_sm_120.jpg";
        const string MissingUrl = "https://covers.invalid/missing_capsule.jpg";
        string diskCoverPath = Path.Combine(CoverCache.CoversDir, $"{ImpossibleAppId}.jpg");
        bool existedBefore = File.Exists(diskCoverPath);

        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        try
        {
            // 1. Transient 404 must leave CoverImage null without marking missing or writing to CoversDir.
            var failedItem = new FeaturedItem(ImpossibleAppId, "Transient Fail", MissingUrl);
            await vm.ResolveFeaturedCoverAsync(failedItem);
            failedItem.CoverImage.Should().BeNull();
            env.Covers.IsKnownMissing(ImpossibleAppId).Should().BeFalse("only a definitive 'no cover' may mark missing");
            if (!existedBefore)
                File.Exists(diskCoverPath).Should().BeFalse("capsule art must never write into CoverCache.CoversDir");

            // 2. Valid HTTP image decodes in memory to a frozen BitmapSource without writing CoversDir.
            env.Handler.CoverBytes = CreateTinyJpegBytes();
            var resultItem = new SearchResultItem(new SteamSearchResult
            {
                AppId = ImpossibleAppId,
                Name = "Impossible Game",
                Icon = CapsuleUrl,
            });
            host.On(_ => vm.SearchResults.Add(resultItem));
            await vm.ResolveSearchCoverAsync(resultItem);

            var featured = new FeaturedItem(ImpossibleAppId, "Impossible Game", CapsuleUrl);
            await vm.ResolveFeaturedCoverAsync(featured);

            env.Covers.IsKnownMissing(ImpossibleAppId).Should().BeFalse();
            if (!existedBefore)
                File.Exists(diskCoverPath).Should().BeFalse("capsule art must never be persisted into CoverCache.CoversDir");

            host.On(_ =>
            {
                var searchBmp = resultItem.CoverImage.Should().BeAssignableTo<System.Windows.Media.Imaging.BitmapSource>().Subject;
                searchBmp.IsFrozen.Should().BeTrue();
                searchBmp.PixelWidth.Should().BeGreaterThan(0);

                var featuredBmp = featured.CoverImage.Should().BeAssignableTo<System.Windows.Media.Imaging.BitmapSource>().Subject;
                featuredBmp.IsFrozen.Should().BeTrue();
                featuredBmp.PixelWidth.Should().BeGreaterThan(0);
            });

            // 3. In-memory URL cache hits on second item with same URL (no extra HTTP fetch).
            int requestsBeforeSecondFeatured = env.Handler.CoverRequests;
            var secondFeatured = new FeaturedItem(ImpossibleAppId + 1, "Same Art", CapsuleUrl);
            await vm.ResolveFeaturedCoverAsync(secondFeatured);
            env.Handler.CoverRequests.Should().Be(requestsBeforeSecondFeatured);
            secondFeatured.CoverImage.Should().BeSameAs(featured.CoverImage);

            // Recycled container (same item re-bound) must not resolve again.
            var assigned = resultItem.CoverImage;
            await vm.ResolveSearchCoverAsync(resultItem);
            resultItem.CoverImage.Should().BeSameAs(assigned);
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_LoadedThenDataContextChanged_ForTheSameItem_ResolvesItsCoverOnce()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Handler.CoverBytes = CreateTinyJpegBytes();
        var vm = env.CreateDownloadVm();
        try
        {
            // Cache miss (impossible appid) → the first resolution goes off-thread, so CoverImage is still null
            // when the second trigger for the same realization arrives.
            var search = new SearchResultItem(new SteamSearchResult
            {
                AppId = 999_999_931,
                Name = "Twice",
                Icon = "https://covers.invalid/capsule.jpg",
            });
            var featured = new FeaturedItem(999_999_932, "Twice", "https://covers.invalid/capsule.jpg");
            host.On(_ => vm.SearchResults.Add(search));

            var first = vm.ResolveSearchCoverAsync(search);
            vm.ResolveSearchCoverAsync(search).Should().BeSameAs(Task.CompletedTask, "the second trigger must not start a second resolution");
            var firstFeatured = vm.ResolveFeaturedCoverAsync(featured);
            vm.ResolveFeaturedCoverAsync(featured).Should().BeSameAs(Task.CompletedTask);

            await Task.WhenAll(first, firstFeatured).WaitAsync(Timeout);
            search.CoverImage.Should().NotBeNull();
            featured.CoverImage.Should().NotBeNull();
            search.CoverImage!.IsFrozen.Should().BeTrue();
            featured.CoverImage!.IsFrozen.Should().BeTrue();
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task CoverCache_TransientFetch_FailedResultIsNeverReplayed_SoTheNextVisitRetries()
    {
        var handler = new StubHttpHandler();
        var covers = new CoverCache(handler);
        const string Url = "https://covers.invalid/flaky_capsule.jpg";

        (await covers.GetOrFetchTransientAsync(Url).WaitAsync(Timeout)).Should().BeNull();
        handler.CoverRequests.Should().Be(1);

        // The network recovers: the 404's finished task must not still sit in the in-flight map.
        handler.CoverBytes = CreateTinyJpegBytes();
        var art = await covers.GetOrFetchTransientAsync(Url).WaitAsync(Timeout);

        art.Should().NotBeNull("a failed fetch must not stay in flight and replay null for the rest of the session");
        handler.CoverRequests.Should().Be(2);
        (await covers.GetOrFetchTransientAsync(Url).WaitAsync(Timeout)).Should().BeSameAs(art, "a success is served from the LRU");
        handler.CoverRequests.Should().Be(2);
    }

    [Theory]
    [InlineData("Settings_ManifestBackup_Title", "BackupMaintenance")]
    [InlineData("Home_SteamState", "InstallNetwork")]
    public void HomeView_SettingsShortcuts_OpenTheMatchingSettingsTab(string automationName, string category)
    {
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "Views", "HomeView.xaml"));
        var button = System.Text.RegularExpressions.Regex.Match(
            xaml, $@"<Button[^>]*?Strings\.{automationName}\}}""[^>]*>", System.Text.RegularExpressions.RegexOptions.Singleline);

        button.Success.Should().BeTrue($"HomeView has a {automationName} shortcut");
        button.Value.Should().Contain("OpenSettingsCommand").And.Contain($"vm:SettingsCategory.{category}");
    }

    [Fact]
    public async Task DownloadView_FeaturedCardSelection_UsesSubtleBorderInsteadOfSolidAccentAndPreservesFocusRing()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                vm.TopSellers.Add(new FeaturedItem(999_999_941, "Selected Game", null));
                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                view.TopSellersList.SelectedIndex = 0;
                view.TopSellersList.UpdateLayout();
                Flush();

                var container = (ListBoxItem)view.TopSellersList.ItemContainerGenerator.ContainerFromIndex(0);
                container.FocusVisualStyle.Should().BeSameAs(Application.Current.FindResource("DefaultControlFocusVisualStyle"));

                var selectionBorder = Named<Border>(container, "SelectionBorder");
                var accentSolid = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;
                var accentTint = ((SolidColorBrush)Application.Current.TryFindResource("AccentTintBrush")).Color;
                var accentOutline = ((SolidColorBrush)Application.Current.TryFindResource("AccentOutlineBrush")).Color;

                ((SolidColorBrush)selectionBorder.Background).Color.Should().Be(accentTint);
                ((SolidColorBrush)selectionBorder.Background).Color.Should().NotBe(accentSolid);
                ((SolidColorBrush)selectionBorder.BorderBrush).Color.Should().Be(accentOutline);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 1.10.0 Add panel: × clears the search (like Manage/Depots/Fixes), the drop zone steps aside while results are
    /// shown and comes back when the search is cleared (or a paste has a result to report), the Ctrl+V hint lives
    /// once, as a badge inside the zone, and the offline block has its own header with a count. Compiled BAML.
    /// </summary>
    [Theory]
    [InlineData(560)]
    [InlineData(900)]
    public async Task DownloadView_ClearSearch_HidesDropZoneDuringSearch_AndShowsCtrlVOnceInsideTheZone(double width)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        string depotCache = Path.Combine(_root, $"steam-add-{width}", "depotcache");
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(999_981, "addappid(999981)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Beta Quest").Failed.Should().BeFalse();
        ManifestBackupStore.BackupGenerated(999_982, "addappid(999982)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Beta Quest II").Failed.Should().BeFalse();

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            var vm = env.CreateDownloadVm(offline: true);
            vm.ShowImportPanel.Should().BeTrue("idle page: the drop zone is offered");
            vm.HasSearchText.Should().BeFalse();
            await vm.SearchLocalAsync("beta", debounceMs: 0);
            vm.LocalResults.Should().HaveCount(2);

            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                vm.SearchText = "beta"; // on the UI thread: the debounced searches resume on its dispatcher
                var view = CompiledBaml.LoadView("Views/DownloadView.xaml");
                view.DataContext = vm;
                window = MakeOffscreenWindow(view, width: width, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                var clear = Named<Wpf.Ui.Controls.Button>(view, "ClearSearchButton");
                var search = Named<Wpf.Ui.Controls.TextBox>(view, "SearchBox");
                var importPanel = Named<StackPanel>(view, "ImportPanel");
                search.ClearButtonEnabled.Should().BeFalse("one clear affordance: our × inside the box's right edge");
                clear.IsVisible.Should().BeTrue();
                System.Windows.Automation.AutomationProperties.GetName(clear).Should().Be(Resources.Strings.Common_ClearSearch);

                // Searching with offline results: the zone steps aside, the offline block has a header + count.
                importPanel.Visibility.Should().Be(Visibility.Collapsed, "results get the card while a search shows them");
                var count = Named<Border>(view, "LocalResultsCount");
                count.IsVisible.Should().BeTrue();
                AllDescendants<TextBlock>(count).Single().Text.Should().Be("2");

                // A paste during the search reports in the zone, so the zone comes back for its result line.
                vm.Drop.ResultText = "1 installed";
                window.UpdateLayout();
                importPanel.Visibility.Should().Be(Visibility.Visible);
                vm.Drop.ResultText = null;
                window.UpdateLayout();
                importPanel.Visibility.Should().Be(Visibility.Collapsed);

                // × clears: back to the idle card, zone visible again, × hidden.
                clear.Command!.Execute(null);
                window.UpdateLayout();
                Flush();
                vm.SearchText.Should().BeEmpty();
                importPanel.Visibility.Should().Be(Visibility.Visible);
                clear.Visibility.Should().Be(Visibility.Collapsed);

                // The Ctrl+V hint is shown exactly once, inside the zone, never as the old loose sentence.
                var texts = AllDescendants<TextBlock>(view).Where(t => t.IsVisible).Select(t => t.Text).ToList();
                texts.Should().NotContain(Resources.Strings.Add_PasteHint, "the loose hint under the zone was duplicate text");
                texts.Count(t => t.Contains("Ctrl+V", StringComparison.Ordinal)).Should().Be(1);
                var badge = Named<Border>(view, "PasteShortcutBadge");
                badge.IsVisible.Should().BeTrue();
                badge.IsDescendantOf(Named<FrameworkElement>(view, "AddDropZone")).Should().BeTrue();
                badge.ToolTip.Should().Be(Resources.Strings.Add_PasteHint);
                System.Windows.Automation.AutomationProperties.GetHelpText(Named<Wpf.Ui.Controls.Button>(view, "CompactBrowseButton"))
                    .Should().Be(Resources.Strings.Add_PasteHint, "the sentence must reach a screen reader via a focusable control");

                // An old drop/paste result must not pin the zone open under the NEXT search's results.
                vm.Drop.ResultText = "1 installed";
                vm.SearchText = "beta";
                vm.Drop.HasResult.Should().BeFalse("typing a new search retires the last drop result");
                vm.LocalResults.Add(new LocalPackageRowViewModel(vm,
                    new LocalPackageHit(999_981, "Beta Quest", LocalPackageOrigin.LocalBackup, LuaOnly: false)));
                vm.ShowImportPanel.Should().BeFalse();

                // Whitespace counts as text for the × (like Manage/Fixes/Depots) but runs no search.
                vm.ClearSearchCommand.Execute(null);
                vm.SearchText = "   ";
                vm.HasSearchText.Should().BeTrue();
                vm.ShowImportPanel.Should().BeTrue();
                vm.ClearSearchCommand.Execute(null);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 1.10.0: the featured strips keep the first card's keyboard focus ring inside the strip's viewport (it is drawn
    /// on the ScrollContentPresenter's own clipped adorner layer), and the row header lines up with the cards.
    /// Before: the first item sat at 0,0 of the viewport, so the ring's outset was cut off on the left and top.
    /// </summary>
    [Theory]
    [InlineData(548)]   // 760 px window minus the 212 px expanded pane
    [InlineData(1708)]  // maximized 1920 px minus the pane (content capped at 1040)
    public async Task DownloadView_FeaturedStrip_LeavesRoomForTheFocusRing_AndAlignsHeaderWithCards(double width)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(app =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                for (int i = 0; i < 12; i++) vm.TopSellers.Add(new FeaturedItem(999_999_900 + i, "Game " + i, null));
                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: width, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                var fvs = (Style)app.FindResource("DefaultControlFocusVisualStyle");
                var template = (ControlTemplate)fvs.Setters.OfType<Setter>().First(s => s.Property == Control.TemplateProperty).Value;
                double outset = Math.Max(0, -((FrameworkElement)template.LoadContent()).Margin.Left);

                var list = view.TopSellersList;
                var presenter = AllDescendants<System.Windows.Controls.ScrollContentPresenter>(list).First();
                var item0 = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                Rect box = item0.TransformToAncestor(presenter).TransformBounds(new Rect(item0.RenderSize));
                box.Left.Should().BeGreaterThanOrEqualTo(Math.Max(outset, 4), "the first card's focus ring must fit in the viewport");
                box.Top.Should().BeGreaterThanOrEqualTo(Math.Max(outset, 4), "and its top edge too");

                var header = (FrameworkElement)((StackPanel)list.Parent).Children[0];
                double headerLeft = header.TransformToAncestor(view.ContentHost).Transform(new Point(0, 0)).X;
                double cardLeft = Named<Grid>(item0, "CardHost").TransformToAncestor(view.ContentHost).Transform(new Point(0, 0)).X;
                headerLeft.Should().BeApproximately(cardLeft, 2, "the row title starts where its cards start");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DropZone_IsCompact_DefaultsFalse_AndDownloadViewUsesCompactInlineDropZone()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                new DropZone().IsCompact.Should().BeFalse();

                var view = new DownloadView(vm);
                foreach (double height in new[] { 560.0, 760.0 })
                {
                    if (window is null)
                    {
                        window = MakeOffscreenWindow(view, width: 900, height: height);
                        window.Show();
                    }
                    else
                    {
                        window.Height = height;
                    }

                    window.UpdateLayout();
                    Flush();

                    view.AddDropZone.IsCompact.Should().BeTrue();
                    view.AddDropZone.IsVisible.Should().BeTrue();
                    view.AddDropZone.ActualHeight.Should().BeGreaterThan(0).And.BeLessThan(120);
                    view.ContentHost.Opacity.Should().Be(1);
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DropZone_EachMode_ShowsExactlyOneBox_WithBrowseButton_AndDragHighlight(bool compact)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        try
        {
            host.On(app =>
            {
                LiveRegion.Register(); // before the zone loads: the hook attaches when LiveSetting is applied
                var zone = new DropZone { DataContext = vm.Drop, IsCompact = compact };
                window = MakeOffscreenWindow(zone, width: 760, height: 400);
                window.Show();
                window.UpdateLayout();

                var shown = Named<Border>(zone, compact ? "CompactBox" : "StandardBox");
                var hidden = Named<Border>(zone, compact ? "StandardBox" : "CompactBox");
                shown.IsVisible.Should().BeTrue();
                hidden.Visibility.Should().Be(Visibility.Collapsed, "the other mode's box must not take space or focus");

                var browse = Descendant<Wpf.Ui.Controls.Button>(shown);
                browse.IsVisible.Should().BeTrue();
                browse.Focusable.Should().BeTrue("Browse files is the keyboard path when dragging is impossible");
                System.Windows.Automation.AutomationProperties.GetName(shown).Should().NotBeNullOrWhiteSpace();

                var accent = ((SolidColorBrush)app.FindResource("AccentBrush")).Color;
                vm.Drop.IsDragOver = true;
                window.UpdateLayout();
                ((SolidColorBrush)shown.BorderBrush).Color.Should().Be(accent, "a drag over the zone must light up the visible box");
                vm.Drop.IsDragOver = false;
                window.UpdateLayout();
                ((SolidColorBrush)shown.BorderBrush).Color.Should().NotBe(accent);

                // The hidden box still loads (Collapsed elements get Loaded), so its result line must not be a
                // live region too, or a screen reader hears every drop result twice.
                var announced = new List<TextBlock>();
                var originalAnnounce = LiveRegion.Announce;
                LiveRegion.Announce = announced.Add;
                try
                {
                    vm.Drop.ResultText = "Installed 1 file";
                    window.UpdateLayout();
                    announced.Should().ContainSingle("one drop result is one announcement");
                    announced[0].IsDescendantOf(shown).Should().BeTrue("the visible box is the one that speaks");
                }
                finally
                {
                    LiveRegion.Announce = originalAnnounce;
                }
            });
        }
        finally
        {
            host.On(_ => window?.Close());
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DownloadView_EveryCover_IsPaintedByARoundedImageBrush_SoNoSquareCornerOverrunsTheCard()
    {
        // WPF never clips a child to its parent Border's CornerRadius: an <Image> inside a rounded Border keeps
        // square corners that poke past the rounded stroke. Covers must be the ImageBrush background of a Border
        // whose own CornerRadius nests inside the card (card radius minus its 1 px stroke).
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        try
        {
            host.On(app =>
            {
                var view = new DownloadView(vm);
                var featured = (FrameworkElement)((DataTemplate)view.FindResource("FeaturedCardTemplate")).LoadContent();
                double large = ((CornerRadius)app.FindResource("RadiusLarge")).TopLeft;
                double medium = ((CornerRadius)app.FindResource("RadiusMedium")).TopLeft;
                double small = ((CornerRadius)app.FindResource("RadiusSmall")).TopLeft;
                var searchRow = (FrameworkElement)view.SearchResultsList.ItemTemplate.LoadContent();

                foreach (var (root, expectedTopRadius) in new[]
                         {
                             (featured, large - 1), ((FrameworkElement)view.DetailsCard, medium), (searchRow, small),
                         })
                {
                    AllDescendants<Image>(root).Should().BeEmpty("a raw Image is never clipped to the rounded corners");
                    var art = Descendant<Border>(root, b => b.Background is ImageBrush);
                    art.CornerRadius.TopLeft.Should().Be(expectedTopRadius);
                    art.CornerRadius.TopRight.Should().Be(expectedTopRadius);
                    ((ImageBrush)art.Background).Stretch.Should().Be(Stretch.UniformToFill, "capsule art fills the slot without distortion");
                }
            });
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(548, 500)]  // 760 px MinWidth minus the 212 px expanded pane: the dialog must shrink, not clip
    [InlineData(1000, 520)] // wide window: capped at its design width
    public async Task OverwriteConfirm_FitsTheNarrowestContentWidth_AndDiffRowsReachTheSteamDbCommand(double hostWidth, double expectedDialogWidth)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                vm.ConfirmTitle = "Overwrite the existing lua for a game with a deliberately long name?";
                vm.DiffAdded = [new DiffRow("Depot 1", "1 · 1 MB", IsDlc: true, IsShared: false, "https://steamdb.info/depot/1/")];
                vm.IsConfirmingOverwrite = true;

                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(new Grid { Width = hostWidth, Children = { view } }, width: 1100, height: 700);
                window.Show();
                window.UpdateLayout();
                Flush();

                var dialog = Named<Border>(view.OverwriteOverlayHost, "ConfirmDialog");
                dialog.ActualWidth.Should().BeApproximately(expectedDialogWidth, 0.5,
                    "the dialog keeps its 24 px margins inside the view instead of being clipped");

                var row = Descendant<Button>(dialog, b => b.CommandParameter is DiffRow);
                row.Command.Should().BeSameAs(vm.OpenSteamDbCommand, "ElementName=Root must resolve from inside the DataTemplate");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_DetailsCover_KnownMissingHeader_StillShowsInMemoryWithoutTouchingDisk()
    {
        Directory.CreateDirectory(_root);
        const long Game = 999_999_983;
        var env = new TestEnv(_root, host);
        env.Handler.CoverBytes = CreateTinyJpegBytes();
        var vm = env.CreateDownloadVm();
        try
        {
            // A network blip elsewhere (Fixes marks any failure) left this appid "known missing": EnsureAsync
            // is skipped, but the details header must still show from its URL, as it did before 1.8.11.
            env.Covers.MarkMissing(Game);
            var details = new GameDetails { AppId = Game, Name = "Blip", HeaderImage = "https://covers.invalid/header_blip.jpg" };

            host.On(_ => vm.Details = details);
            await vm.ResolveDetailsCoverAsync(details).WaitAsync(Timeout);

            vm.DetailsCoverImage.Should().NotBeNull();
            env.Covers.GetLocalPath(Game).Should().BeNull("the display-only fallback never writes covers\\<appid>.jpg");
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_DetailsCover_LateResponseForPreviousGame_NeverOverwritesCurrentGame()
    {
        Directory.CreateDirectory(_root);
        const long GameA = 999_999_981;
        const long GameB = 999_999_982;
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        try
        {
            SeedDecodedCover(env, GameA).Should().NotBeNull();

            var detailsA = new GameDetails { AppId = GameA, Name = "A" };
            var detailsB = new GameDetails { AppId = GameB, Name = "B" };

            // User picked A, then B before A's cover landed: A's late resolution must be dropped.
            host.On(_ => vm.Details = detailsB);
            await vm.ResolveDetailsCoverAsync(detailsA);
            vm.DetailsCoverImage.Should().BeNull("a late cover for A must never paint over B's details");

            host.On(_ => vm.Details = detailsA);
            await WaitUntilAsync(() => vm.DetailsCoverImage is not null);
            vm.DetailsCoverImage.Should().BeSameAs(env.Covers.TryGetDecoded(GameA));
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(560)]
    [InlineData(760)]
    public async Task DownloadView_SearchResultsAndDlcList_RealizeBoundedVirtualizedContainers(int windowHeight)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                for (int i = 0; i < 120; i++)
                {
                    vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult
                    {
                        AppId = 999_900_000L + i,
                        Name = $"Game Result {i}",
                    }));
                    vm.DlcDepots.Add(new DlcDepot
                    {
                        DepotId = (999_900_000L + i).ToString(),
                        Language = "english",
                        OsList = "windows",
                        Included = i % 2 == 0,
                    });
                }
                vm.IsResultsOpen = true;
                vm.DlcInfo = new DlcInfo
                {
                    AppId = "999999992",
                    DepotCount = 120,
                    HaveCount = 60,
                    MissingCount = 60,
                    Depots = [.. vm.DlcDepots],
                };

                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: windowHeight);
                window.Show();
                window.UpdateLayout();
                Flush();
                window.UpdateLayout();

                foreach (var list in new[] { view.SearchResultsList, view.DlcSectionHost.DlcDepotList })
                {
                    VirtualizingPanel.GetIsVirtualizing(list).Should().BeTrue();
                    VirtualizingPanel.GetVirtualizationMode(list).Should().Be(VirtualizationMode.Recycling);
                    VirtualizingPanel.GetScrollUnit(list).Should().Be(ScrollUnit.Pixel);
                    ScrollViewer.GetCanContentScroll(list).Should().BeTrue();
                    list.ActualHeight.Should().BeGreaterThan(0);
                    list.ItemContainerGenerator.ContainerFromIndex(0).Should().NotBeNull();
                    list.ItemContainerGenerator.ContainerFromIndex(119)
                        .Should().BeNull("120 items inside bounded max-height ListBox must virtualize");
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DownloadView_MouseUpOnARow_SelectsOnlyWhenThePressStartedOnThatSameRow()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult { AppId = 999_999_961, Name = "Row A" }));
                vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult { AppId = 999_999_962, Name = "Row B" }));
                vm.IsResultsOpen = true;

                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                FrameworkElement Row(int i) => Named<Grid>(
                    (DependencyObject)view.SearchResultsList.ItemContainerGenerator.ContainerFromIndex(i), "SearchRowHost");

                // Pressed elsewhere (page scrollbar, another row…), released over row A: not a click.
                RaiseMouse(Row(0), UIElement.MouseLeftButtonUpEvent);
                vm.IsResultsOpen.Should().BeTrue("a release without a press on the row is a drag-over, not a click");

                RaiseMouse(Row(1), UIElement.MouseLeftButtonDownEvent);
                RaiseMouse(Row(0), UIElement.MouseLeftButtonUpEvent);
                vm.IsResultsOpen.Should().BeTrue("pressed on B, released on A selects neither");

                // Pressed on A, released OFF the row (the ListBox's capture delivers that release to the list,
                // not the row): the mark must not survive to make a later bare release on A count as a click.
                RaiseMouse(Row(0), UIElement.MouseLeftButtonDownEvent);
                RaiseMouse(view.SearchResultsList, UIElement.MouseUpEvent); // bubbles; each element re-raises its LeftButtonUp
                RaiseMouse(Row(0), UIElement.MouseLeftButtonUpEvent);
                vm.IsResultsOpen.Should().BeTrue("a release elsewhere ends the press");

                // A real click on A: press and release on the same row.
                RaiseMouse(Row(0), UIElement.MouseLeftButtonDownEvent);
                RaiseMouse(Row(0), UIElement.MouseLeftButtonUpEvent);
                vm.IsResultsOpen.Should().BeFalse();
                vm.SearchText.Should().Be("Row A");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DownloadView_FeaturedCard_MouseUpWithoutPressOnTheCard_DoesNotSelect()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Handler.FeaturedJson = """
            {"top_sellers":{"items":[{"id":999999951,"type":0,"name":"Card A","large_capsule_image":"http://covers.invalid/a.jpg"}]},
             "new_releases":{"items":[]}}
            """;
        var vm = env.CreateDownloadVm();
        Window? window = null;
        DownloadView? view = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: 760);
                window.Show();
            });
            await WaitUntilAsync(() => host.On(_ => vm.HasTopSellers));

            host.On(_ =>
            {
                window!.UpdateLayout();
                Flush();
                var card = Named<Grid>(
                    (DependencyObject)view!.TopSellersList.ItemContainerGenerator.ContainerFromIndex(0), "CardHost");

                RaiseMouse(card, UIElement.MouseLeftButtonUpEvent);
                vm.SearchText.Should().BeNullOrEmpty("a release without a press on the card is not a click");

                RaiseMouse(card, UIElement.MouseLeftButtonDownEvent);
                RaiseMouse(card, UIElement.MouseLeftButtonUpEvent);
                vm.SearchText.Should().Be("Card A");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DownloadView_SearchRowCover_ResolvesOnFirstRealizationAndAgainForARecycledItem()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        var coverA = SeedDecodedCover(env, 999_999_941);
        var coverB = SeedDecodedCover(env, 999_999_942);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var itemA = new SearchResultItem(new SteamSearchResult { AppId = 999_999_941, Name = "A" });
                vm.SearchResults.Add(itemA);
                vm.IsResultsOpen = true;

                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                // First realization (Loaded — DataContextChanged does not fire for a fresh template root)…
                itemA.CoverImage.Should().BeSameAs(coverA);

                // …and a container re-bound to another item resolves that item.
                var itemB = new SearchResultItem(new SteamSearchResult { AppId = 999_999_942, Name = "B" });
                vm.SearchResults[0] = itemB;
                window.UpdateLayout();
                Flush();
                itemB.CoverImage.Should().BeSameAs(coverB);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DownloadView_KeyboardUx_SelectsOnlyFromListBoxItem_AndEscapeClosesResultsAndOverwrite()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Handler.DetailsJson = """{"999999993":{"success":true,"data":{"name":"Test Game","steam_appid":999999993,"type":"game","genres":[{"description":"Action"}]}}}""";
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult
                {
                    AppId = 999_999_993,
                    Name = "Test Game",
                }));
                vm.IsResultsOpen = true;

                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: 900, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                // Escape on view closes open search results.
                RaiseKey(view, Key.Escape);
                vm.IsResultsOpen.Should().BeFalse();

                // Enter inside SearchBox (TextBox) must NOT trigger list selection.
                vm.IsResultsOpen = true;
                window.UpdateLayout();
                Flush();
                RaiseKey(view.SearchBox, Key.Enter);
                vm.HasDetails.Should().BeFalse("typing Enter inside SearchBox must not act as a ListBoxItem selection");

                // Enter directly on SearchResultsList ListBoxItem selects item.
                var itemContainer = (ListBoxItem)view.SearchResultsList.ItemContainerGenerator.ContainerFromIndex(0);
                itemContainer.Should().NotBeNull();
                RaiseKey(itemContainer, Key.Enter);
            });

            await WaitUntilAsync(() => vm.HasDetails);
            vm.Details!.AppId.Should().Be(999_999_993);

            // Escape cancels overwrite confirmation overlay.
            host.On(_ =>
            {
                vm.IsConfirmingOverwrite = true;
                var view = (DownloadView)window!.Content;
                RaiseKey(view, Key.Escape);
                vm.IsConfirmingOverwrite.Should().BeFalse();
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(0, 0, 120, false)]      // nothing overflows → page scrolls
    [InlineData(0, 500, 120, false)]    // at the left edge, wheel up → page scrolls
    [InlineData(0, 500, -120, true)]    // at the left edge, wheel down → strip scrolls right
    [InlineData(500, 500, -120, false)] // at the right edge, wheel down → page scrolls
    [InlineData(500, 500, 120, true)]   // at the right edge, wheel up → strip scrolls left
    [InlineData(250, 500, 120, true)]
    public void FeaturedStrip_OnlyClaimsTheWheelWhenItCanActuallyScrollThatWay(
        double offset, double scrollable, int delta, bool expected) =>
        DownloadView.CanScrollHorizontally(offset, scrollable, delta).Should().Be(expected);

    [Fact]
    public async Task DownloadView_WheelAtStripEdge_HandsTheWheelBackToThePage()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        // Eight cards (8 x ~198 px) overflow a 600 px window. http (not https) capsule URLs: RemoteArt
        // rejects them, so rendering never touches the network.
        string items = string.Join(",", Enumerable.Range(1, 8).Select(i =>
            $$"""{"id":99999997{{i}},"type":0,"name":"T{{i}}","large_capsule_image":"http://covers.invalid/{{i}}.jpg"}"""));
        env.Handler.FeaturedJson = $$$"""{"top_sellers":{"items":[{{{items}}}]},"new_releases":{"items":[]}}""";
        var vm = env.CreateDownloadVm();
        Window? window = null;
        DownloadView? view = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new DownloadView(vm); // its ctor kicks LoadFeaturedAsync against the stub
                window = MakeOffscreenWindow(view, width: 600, height: 300);
                window.Show();
            });
            await WaitUntilAsync(() => host.On(_ => vm.HasTopSellers));

            host.On(_ =>
            {
                window!.UpdateLayout();
                Flush();
                var page = Descendant<ScrollViewer>(view!);
                var strip = Descendant<ScrollViewer>(view!.TopSellersList);
                strip.ScrollableWidth.Should().BeGreaterThan(0, "eight cards must overflow a 600 px strip");
                strip.HorizontalOffset.Should().Be(0);
                page.ScrollableHeight.Should().BeGreaterThan(0, "a 300 px window must overflow the Add page");
                page.ScrollToVerticalOffset(page.ScrollableHeight);
                window.UpdateLayout();
                double bottom = page.VerticalOffset;

                // Wheel UP from a card while the strip is already at its left edge: nothing to scroll
                // horizontally, so the page must move instead of the wheel being swallowed.
                var card = (UIElement)view.TopSellersList.ItemContainerGenerator.ContainerFromIndex(0);
                card.Should().NotBeNull();
                RaiseWheel(card, delta: 120);
                window.UpdateLayout();

                strip.HorizontalOffset.Should().Be(0);
                page.VerticalOffset.Should().BeLessThan(bottom,
                    "a strip at its edge must hand the wheel back to the page");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 3. Plugin, About, Mode + App.xaml.cs wiring ──────────────────────────

    [Fact]
    public async Task PluginVm_ConfirmsInstallActivateUninstallViaConfirmRequest_NeverNativeMessageBox()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = new PluginViewModel(env.Plugin, env.Toast);
        try
        {
            // Fail closed when Confirm is null.
            await vm.InstallCommand.ExecuteAsync(null);
            env.Plugin.InstallCalls.Should().Be(0);

            var card = vm.Sources.First(s => !s.IsActive);
            ConfirmRequest? captured = null;

            vm.Confirm = req => { captured = req; return false; };
            await vm.ActivateCommand.ExecuteAsync(card);
            captured.Should().NotBeNull();
            captured!.Heading.Should().Be(card.Slug);
            captured.IsDanger.Should().BeFalse();

            // Set IsInstalled via reflection/status refresh to test Uninstall danger confirmation.
            vm.Confirm = req => { captured = req; return false; };
            vm.GetType().GetProperty(nameof(PluginViewModel.IsInstalled))!.SetValue(vm, true);
            await vm.UninstallCommand.ExecuteAsync(null);
            captured.Should().NotBeNull();
            captured!.IsDanger.Should().BeTrue();
            captured.ConfirmText.Should().Be(Resources.Strings.Plugin_Btn_Uninstall);

            // Confirmed Install reaches FakePluginService.
            vm.Confirm = req => { captured = req; return true; };
            await vm.InstallCommand.ExecuteAsync(null);
            env.Plugin.InstallCalls.Should().Be(1);
            captured!.IsDanger.Should().BeFalse();

            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "ViewModels", "PluginViewModel.cs"));
            src.Should().NotContain("MessageBox.Show");
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void AppCs_WiresHomeConfirmPluginConfirmAndAllHomeNavigationHooks()
    {
        string appCs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "App.xaml.cs"));

        appCs.Should().Contain("HomeViewModel>().Confirm = confirm");
        appCs.Should().Contain("PluginViewModel>().Confirm = confirm");
        appCs.Should().Contain("AddSingleton<GamesHubViewModel>");
        appCs.Should().Contain("AddSingleton<GamesHubView>");
        appCs.Should().Contain("AddSingleton<ExtensionsViewModel>");
        appCs.Should().Contain("AddSingleton<ExtensionsView>");
        appCs.Should().Contain("home.NavigateToAdd");
        appCs.Should().NotContain("home.NavigateToBuilds", "Home no longer has a Builds shortcut");
        appCs.Should().Contain("home.NavigateToDownloads");
        appCs.Should().NotContain("home.NavigateToFixes", "Home no longer has a Fixes shortcut");
        appCs.Should().Contain("ExtensionsTab.Plugin");
        appCs.Should().Contain("ExtensionsTab.Mode");
        appCs.Should().Contain("window.NavigateToExtensions()");
    }

    [Fact]
    public async Task AllModernizedViews_FollowLiveAccentSwitch_HonorReducedMotion_AndPreserveModeToggles()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var homeVm = env.CreateHomeVm();
        var addVm = env.CreateDownloadVm();
        var pluginVm = new PluginViewModel(env.Plugin, env.Toast);
        var aboutVm = new AboutViewModel(new MainViewModel(env.Auth, env.Steam, null!), env.Updates, env.Toast);
        var modeRemoval = new ModeRemovalService(env.Unlocker, env.Removal);
        var amethystVm = new AmethystToolViewModel(env.Amethyst, env.Toast);
        var modeVm = new ModeViewModel(env.Unlocker, env.Toast, env.Steam, modeRemoval, amethystVm);

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var views = new UserControl[]
                {
                    new HomeView(homeVm),
                    new DownloadView(addVm),
                    new PluginView(pluginVm),
                    new AboutView(aboutVm),
                    new ModeView(modeVm),
                };

                window = MakeOffscreenWindow(views[0], width: 960, height: 700);
                window.Show();

                foreach (var v in views)
                {
                    window.Content = v;
                    window.UpdateLayout();
                    Flush();

                    var hostPanel = Named<FrameworkElement>(v, "ContentHost");
                    hostPanel.Opacity.Should().Be(1);
                    if (hostPanel.RenderTransform is TranslateTransform tt)
                    {
                        tt.X.Should().Be(0);
                        tt.Y.Should().Be(0);
                    }
                }

                // Live theme switch must repaint all SurfaceCardBrush / AccentBrush tokens without freezing.
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                var amethystAccent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Green);
                var greenAccent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Red);
                var redAccent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;

                greenAccent.Should().NotBe(amethystAccent);
                redAccent.Should().NotBe(greenAccent);
            });

            string modeXaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "Views", "ModeView.xaml"));
            modeXaml.Should().Contain("ToggleDenuvoAliasesCommand");
            modeXaml.Should().Contain("ToggleShadowRecordCommand");
            modeXaml.Should().Contain("ToggleShadowAutoMigrateCommand");
            modeXaml.Should().Contain("ShowShadowRecordHint");
            modeXaml.Should().Contain("AutomationProperties.LiveSetting=\"Polite\"");
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            homeVm.Dispose();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(560, 560, 1)]
    [InlineData(960, 560, 2)]
    [InlineData(960, 760, 2)]
    public async Task AboutView_RendersCleanlyAtNarrowMinAndDesktopSizes_AndFollowsLiveAccentSwitch(
        int width, int height, int expectedColumns)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var mainVm = new MainViewModel(env.Auth, env.Steam, null!, env.Settings);
        var aboutVm = new AboutViewModel(mainVm, env.Updates, env.Toast);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var view = new AboutView(aboutVm);
                window = MakeOffscreenWindow(view, width: width, height: height);
                window.Show();
                window.UpdateLayout();
                Flush();

                view.ContentHost.Opacity.Should().Be(1);
                view.ContentHost.ActualHeight.Should().BeGreaterThan(0);
                view.InfoCardsGrid.Columns.Should().Be(expectedColumns);

                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Green);
                window.UpdateLayout();
                var greenAccent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Red);
                window.UpdateLayout();
                var redAccent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;
                redAccent.Should().NotBe(greenAccent);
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
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

    private static Window MakeOffscreenWindow(UIElement content, double width = 1000, double height = 760) => new()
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

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
        Descendant<T>(root, e => e.Name == name);

    private static T Descendant<T>(DependencyObject root, Func<T, bool>? match = null) where T : DependencyObject
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T hit && !ReferenceEquals(node, root) && (match is null || match(hit))) return hit;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        throw new InvalidOperationException($"no {typeof(T).Name} under {root}");
    }

    private static List<T> AllDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var hits = new List<T>();
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T hit) hits.Add(hit);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return hits;
    }

    private static void RaiseKey(UIElement source, Key key)
    {
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        source.RaiseEvent(preview);
        if (!preview.Handled)
        {
            source.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), 0, key)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
        }
    }

    private static void RaiseMouse(UIElement target, RoutedEvent routedEvent) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = routedEvent });

    /// <summary>Seeds CoverCache's decoded cache from a temp JPEG — never touches the user's covers folder.</summary>
    private ImageSource SeedDecodedCover(TestEnv env, long appId)
    {
        string jpeg = Path.Combine(_root, $"{appId}.jpg");
        File.WriteAllBytes(jpeg, CreateTinyJpegBytes());
        return env.Covers.GetOrDecode(appId, jpeg)!;
    }

    private byte[] CreateTinyJpegBytes()
    {
        byte[] bytes = [];
        host.On(_ =>
        {
            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                System.Windows.Media.Imaging.BitmapSource.Create(4, 4, 96, 96, PixelFormats.Gray8, null, new byte[16], 4)));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            bytes = ms.ToArray();
        });
        return bytes;
    }

    [Fact]
    public async Task AddVm_FindsAndInstallsAnOfflineBackup_WithHubcapUnreachable()
    {
        // 1.9.5: the Add search lists the local vault beside the online results and installs a hit in one click,
        // with no network at all (the stub handler answers nothing useful here).
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        const long app = 999_995;
        string depotCache = Path.Combine(_root, "other-steam", "depotcache"); // its parent must not hold the vault
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(app, "addappid(999995)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Offline Quest").Failed.Should().BeFalse();

        var offline = env.CreateDownloadVm(offline: true);
        await offline.SearchLocalAsync("offline q", debounceMs: 0);
        offline.HasLocalResults.Should().BeTrue();
        var row = offline.LocalResults.Should().ContainSingle().Subject;
        (row.AppId, row.Name, row.LuaOnly).Should().Be((app, "Offline Quest", true));
        row.OriginLabel.Should().Be(LuaToolsGui.Resources.Strings.Add_Local_Badge_Backup);

        await offline.InstallLocalAsync(row);
        offline.LocalFailed.Should().BeFalse(offline.LocalStatus);
        File.Exists(Path.Combine(env.PlugDir, "999995.lua")).Should().BeTrue();

        // Without the service (or with an empty query) the section stays hidden instead of throwing.
        var online = env.CreateDownloadVm();
        await online.SearchLocalAsync("offline q", debounceMs: 0);
        online.HasLocalResults.Should().BeFalse();
        await offline.SearchLocalAsync("  ", debounceMs: 0);
        offline.HasLocalResults.Should().BeFalse();
    }

    [Fact]
    public async Task AddVm_ClearsLocalResults_OnSeedSearch()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        string depotCache = Path.Combine(_root, "other-steam-seed", "depotcache");
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(999_996, "addappid(999996)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Seed Quest").Failed.Should().BeFalse();

        var offline = env.CreateDownloadVm(offline: true);
        await offline.SearchLocalAsync("seed q", debounceMs: 0);
        offline.HasLocalResults.Should().BeTrue();

        offline.SeedSearch(999_996);

        offline.HasLocalResults.Should().BeFalse();
        offline.LocalStatus.Should().BeNull();
    }

    [Fact]
    public async Task LocalStatus_UsesDangerBrushOnFailure_AndSettingsBackupButtonsDoNotClipAt560Px()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        string depotCache = Path.Combine(_root, "other-steam-ui", "depotcache");
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(999_997, "addappid(999997)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Broken Quest").Failed.Should().BeFalse();

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            var offline = env.CreateDownloadVm(offline: true);
            offline.LocalFailed = true;
            offline.LocalStatus = "Offline failure message";

            var backupVm = new ManifestBackupViewModel(env.Settings, env.Backup)
            {
                Missing = [480],
            };

            host.On(app =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var localSection = new AddLocalPackagesSection { DataContext = offline };
                var backupSection = new SettingsManifestBackupSection { DataContext = backupVm };
                var panel = new StackPanel();
                panel.Children.Add(localSection);
                panel.Children.Add(backupSection);

                window = MakeOffscreenWindow(panel, width: 560, height: 760);
                window.Show();
                window.UpdateLayout();
                Flush();

                var statusTb = AllDescendants<TextBlock>(localSection).Single(tb => tb.Text == "Offline failure message");
                var danger = ((SolidColorBrush)app.FindResource("DangerBrush")).Color;
                ((SolidColorBrush)statusTb.Foreground).Color.Should().Be(danger);

                var buttons = AllDescendants<Wpf.Ui.Controls.Button>(backupSection).Where(b => b.IsVisible).ToList();
                buttons.Should().NotBeEmpty();
                foreach (var b in buttons)
                {
                    foreach (var tb in AllDescendants<TextBlock>(b).Where(t => !string.IsNullOrEmpty(t.Text)))
                    {
                        var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(tb);
                        if (clip is not null && !clip.Bounds.IsEmpty)
                            clip.Bounds.Width.Should().BeGreaterThanOrEqualTo(tb.RenderSize.Width - 0.5, tb.Text);
                    }
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("pt-BR", 560)]
    [InlineData("pt-BR", 900)]
    [InlineData("en", 560)]
    [InlineData("en", 900)]
    [InlineData("de", 560)]
    public async Task SettingsManifestBackup_AndAddLocalPackages_LayoutCleanlyAcrossWidthsAndLocales(
        string cultureName, double width)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        string depotCache = Path.Combine(_root, $"steam-{cultureName}-{width}", "depotcache");
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(999_991, "addappid(999991)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Alpha Quest").Failed.Should().BeFalse();
        ManifestBackupStore.BackupGenerated(999_992, "addappid(999992)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Alpha Quest II").Failed.Should().BeFalse();

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(cultureName);
            var offline = env.CreateDownloadVm(offline: true);
            await offline.SearchLocalAsync("alpha", debounceMs: 0);
            offline.LocalResults.Should().HaveCount(2);

            host.On(_ =>
            {
                CultureInfo.CurrentUICulture = new CultureInfo(cultureName);
                Motion.AnimationsEnabledProvider = static () => false;

                var backupVm = new ManifestBackupViewModel(env.Settings, env.Backup)
                {
                    Missing = [480],
                };
                backupVm.ShowStatusBar.Should().BeFalse("idle state with no status hides the banner");

                var localSection = CompiledBaml.LoadView("Views/AddLocalPackagesSection.xaml");
                localSection.DataContext = offline;
                var backupSection = CompiledBaml.LoadView("Views/SettingsManifestBackupSection.xaml");
                backupSection.DataContext = backupVm;

                var panel = new StackPanel();
                panel.Children.Add(localSection);
                panel.Children.Add(backupSection);

                window = MakeOffscreenWindow(panel, width: width, height: 960);
                window.Show();
                window.UpdateLayout();
                Flush();

                var statusBanner = Named<Border>(backupSection, "StatusBanner");
                statusBanner.IsVisible.Should().BeFalse();

                backupVm.Status = "Checked: 2 healthy";
                backupVm.ShowStatusBar.Should().BeTrue();
                window.UpdateLayout();
                Flush();
                statusBanner.IsVisible.Should().BeTrue();

                // Every action command sits cleanly in its Fluent row, and Cancel stays wired inside the banner.
                var allButtons = AllDescendants<Wpf.Ui.Controls.Button>(backupSection).ToList();
                var visibleActionCommands = new System.Windows.Input.ICommand[]
                {
                    backupVm.BackupAllCommand,
                    backupVm.GenerateMissingCommand,
                    backupVm.VerifyCommand,
                    backupVm.ExportIndexCommand,
                    backupVm.ImportFolderCommand,
                };
                foreach (var cmd in visibleActionCommands)
                {
                    allButtons.Should().Contain(b => ReferenceEquals(b.Command, cmd) && b.IsVisible,
                        $"expected visible button for command at {width} px ({cultureName})");
                }
                allButtons.Should().Contain(b => ReferenceEquals(b.Command, backupVm.CancelRunCommand));

                // No visible TextBlock inside SettingsManifestBackupSection (titles, descriptions, button labels,
                // hints, or status banner) is clipped horizontally at narrow (560 px) or wide (900 px) layout.
                foreach (var tb in AllDescendants<TextBlock>(backupSection)
                    .Where(t => t.IsVisible && !string.IsNullOrEmpty(t.Text)))
                {
                    for (DependencyObject? node = tb; node is not null; node = VisualTreeHelper.GetParent(node))
                    {
                        if (node is FrameworkElement fe
                            && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(fe) is { } clip
                            && !clip.Bounds.IsEmpty)
                        {
                            clip.Bounds.Width.Should().BeGreaterThanOrEqualTo(fe.RenderSize.Width - 0.5,
                                $"text '{tb.Text}' clipped at {width} px ({cultureName})");
                        }
                        if (ReferenceEquals(node, backupSection)) break;
                    }
                }

                // 1.10.0 audit: with the actions in an Auto column the description was squeezed to ~150 px at 560 px.
                // 1.10.2 (SettingsRowActionsStyle): below 720 px the actions drop UNDER the text, which keeps the row's
                // width; from 720 px they sit beside it and the description still keeps well over a third of the row.
                double minShare = backupSection.ActualWidth >= 720 ? 0.45 : 0.8;
                foreach (string desc in new[]
                         {
                             Resources.Strings.Settings_ManifestBackup_RowLibrary_Desc,
                             Resources.Strings.Settings_ManifestBackup_RowAudit_Desc,
                             Resources.Strings.Settings_ManifestBackup_RowExchange_Desc,
                         })
                {
                    var tb = AllDescendants<TextBlock>(backupSection).Single(t => t.Text == desc);
                    tb.ActualWidth.Should().BeGreaterThan(backupSection.ActualWidth * minShare,
                        $"the description '{desc}' must not be squeezed by its buttons at {width} px ({cultureName})");
                }

                // Consecutive rows in AddLocalPackagesSection must keep visible vertical separation between Install buttons.
                var installButtons = AllDescendants<Wpf.Ui.Controls.Button>(localSection)
                    .Where(b => b.IsVisible)
                    .ToList();
                installButtons.Should().HaveCount(2);
                var pos0 = installButtons[0].TransformToAncestor(localSection).Transform(new Point(0, 0));
                var pos1 = installButtons[1].TransformToAncestor(localSection).Transform(new Point(0, 0));
                var (upperBtn, upperY, lowerY) = pos0.Y <= pos1.Y
                    ? (installButtons[0], pos0.Y, pos1.Y)
                    : (installButtons[1], pos1.Y, pos0.Y);
                double verticalGap = lowerY - (upperY + upperBtn.ActualHeight);
                verticalGap.Should().BeGreaterThanOrEqualTo(8.0,
                    $"adjacent Install buttons in AddLocalPackagesSection must not touch vertically at {width} px");
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalUiCulture;
            host.On(_ =>
            {
                CultureInfo.CurrentUICulture = originalUiCulture;
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Real input order: tunnelling PreviewMouseWheel first, then bubbling MouseWheel unless handled.</summary>
    private static void RaiseWheel(UIElement source, int delta)
    {
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        source.RaiseEvent(preview);
        if (!preview.Handled)
            source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("Timed out waiting for test condition.");
            await Task.Delay(15);
        }
    }
}
