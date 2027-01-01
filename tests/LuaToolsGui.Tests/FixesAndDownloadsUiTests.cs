using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// End-to-end UI, virtualization, CoverCache, GPU motion, accessibility, and queue-safety tests for
/// the modernized Fixes (<see cref="FixesView"/>, <see cref="FixesListView"/>,
/// <see cref="FixesDetailFlyout"/>) and Downloads (<see cref="DownloadsView"/>,
/// <see cref="DownloadsViewModel"/>) panels.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class FixesAndDownloadsUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-fixes-downloads-tests", Guid.NewGuid().ToString("N"));

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private sealed class StubApiHandler : HttpMessageHandler
    {
        public int Requests;
        public string ListingsJson { get; set; } = DefaultListingsJson;
        public string FixesJson { get; set; } = DefaultFixesJson;

        public const string DefaultListingsJson = """
            {
              "games": [
                {
                  "appid": "400",
                  "name": "Portal",
                  "header_image": "https://cdn.example.invalid/400.jpg",
                  "fixCount": 2,
                  "tags": [{ "id": "t-online", "name": "Online", "slug": "online" }]
                },
                {
                  "appid": "620",
                  "name": "Portal 2",
                  "header_image": "https://cdn.example.invalid/620.jpg",
                  "fixCount": 1,
                  "tags": [{ "id": "t-bypass", "name": "Bypass", "slug": "bypass" }]
                }
              ],
              "tags": [
                { "id": "t-online", "name": "Online", "slug": "online" },
                { "id": "t-bypass", "name": "Bypass", "slug": "bypass" }
              ]
            }
            """;

        public const string DefaultFixesJson = """
            {
              "appid": "400",
              "name": "Portal",
              "fixes": [
                {
                  "id": "fix-1",
                  "title": "1.0",
                  "description": "Co-op fix",
                  "tags": [{ "id": "t-online", "name": "Online", "slug": "online" }],
                  "hasManifest": true,
                  "hasFix": true,
                  "createdAt": "2026-10-01T00:00:00Z"
                },
                {
                  "id": "fix-2",
                  "title": "2.0",
                  "description": "Offline bypass",
                  "tags": [{ "id": "t-bypass", "name": "Bypass", "slug": "bypass" }],
                  "hasManifest": true,
                  "hasFix": false,
                  "createdAt": "2026-10-02T00:00:00Z"
                }
              ]
            }
            """;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string hostName = request.RequestUri?.Host ?? "";
            string path = request.RequestUri?.AbsolutePath ?? "";

            if (hostName == "raw.githubusercontent.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            Interlocked.Increment(ref Requests);

            if (path.Contains("/fixes", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(FixesJson),
                });
            }

            if (path.Contains("/listings", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ListingsJson),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class FixesEnv
    {
        public string SteamRoot { get; }
        public string PlugDir { get; }
        public string SettingsDir { get; }
        public StubApiHandler Handler { get; } = new();
        public SettingsService Settings { get; }
        public CacheService Cache { get; }
        public CoverCache Covers { get; }
        public DownloadQueue Queue { get; }
        public FixesViewModel Vm { get; }

        public FixesEnv(string root, ThemeHost host)
        {
            SteamRoot = Path.Combine(root, "Steam");
            PlugDir = Path.Combine(SteamRoot, "config", "stplug-in");
            SettingsDir = Path.Combine(root, "settings");
            string cacheDir = Path.Combine(root, "cache");
            string apiCacheDir = Path.Combine(root, "apicache");

            Directory.CreateDirectory(PlugDir);
            Directory.CreateDirectory(Path.Combine(SteamRoot, "steamapps"));
            Directory.CreateDirectory(SettingsDir);
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(apiCacheDir);

            Settings = new SettingsService(SettingsDir) { SteamPathOverride = SteamRoot };
            Cache = new CacheService(cacheDir);
            var steam = new SteamService(Settings);
            var library = new SteamLibraryService(steam);
            var vault = new LuaVault(() => steam.StPlugInDir, Path.Combine(root, "vault"));
            var installer = new LuaInstaller(steam, Settings, Cache, vault);
            var auth = new AuthService(Handler, Path.Combine(root, "auth.dat"));
            Covers = new CoverCache(Handler);
            var toast = new ToastService();

            var api = new LuaToolsApiClient(auth, null!, Covers, null!, Settings)
            {
                CacheDirectory = apiCacheDir,
            };
            typeof(LuaToolsApiClient).GetField("_http", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(api, new HttpClient(Handler) { BaseAddress = new Uri("https://lua.tools") });

            Queue = host.On(_ => new DownloadQueue(Cache));
            Vm = new FixesViewModel(
                api, auth, installer, steam, library, Covers, toast, Settings, new DenuvoFixService(), Queue)
            {
                RestartSteamOverride = () => false,
            };
        }

        public void WriteLua(long appId) =>
            File.WriteAllText(Path.Combine(PlugDir, $"{appId}.lua"), $"addappid({appId})\n");
    }

    // ── 1. Settings persistence for FixesViewMode ────────────────────────────

    [Fact]
    public void Settings_FixesViewMode_DefaultsToGrid_PersistsAndHandlesCorruptValues()
    {
        string dir = Path.Combine(_root, "settings-fixes");
        Directory.CreateDirectory(dir);
        string settingsPath = Path.Combine(dir, "settings.json");

        var initial = new SettingsService(dir);
        initial.FixesViewMode.Should().Be(LibraryViewMode.Grid);
        File.Exists(settingsPath).Should().BeFalse("default Grid value should not create settings.json");

        initial.FixesViewMode = LibraryViewMode.List;
        File.Exists(settingsPath).Should().BeTrue("SaveCore must retain settings.json when only FixesViewMode is set");
        new SettingsService(dir).FixesViewMode.Should().Be(LibraryViewMode.List);

        initial.FixesViewMode = LibraryViewMode.Grid;
        File.Exists(settingsPath).Should().BeFalse("reverting FixesViewMode back to default cleans empty settings.json");

        File.WriteAllText(settingsPath, """{ "FixesViewMode": "garbled", "FixesPageSize": 48 }""");
        var corrupt = new SettingsService(dir);
        corrupt.FixesViewMode.Should().Be(LibraryViewMode.Grid);
        corrupt.FixesPageSize.Should().Be(48);
    }

    // ── 2. FixesViewModel Blocos <-> Lista + Filters + CoverCache ────────────

    [Fact]
    public async Task FixesVm_GridListSwitch_FiltersAndCoverCache_PreserveStateWithZeroExtraHttp()
    {
        Directory.CreateDirectory(_root);
        var env = new FixesEnv(_root, host);
        env.WriteLua(400);
        await env.Vm.LoadAsync();

        string jpg = WriteJpeg("400.jpg", 32, 16);
        var cachedBitmap = env.Covers.GetOrDecode(400, jpg);
        cachedBitmap.Should().NotBeNull();

        env.Vm.Items.Should().HaveCount(2);
        var portalCard = env.Vm.Items.Single(g => g.AppId == "400");
        await portalCard.EnsureCoverAsync(env.Covers);
        portalCard.CoverImage.Should().BeSameAs(cachedBitmap, "Fixes cards must reuse CoverCache's frozen decoded bitmap");

        env.Vm.MyGamesHint.Should().Contain("1");
        env.Vm.SearchText = "Portal";
        env.Vm.SelectTagCommand.Execute("t-online");
        env.Vm.Items.Should().ContainSingle(g => g.AppId == "400");

        int requestsBeforeSwitch = env.Handler.Requests;
        env.Vm.ViewMode = LibraryViewMode.List;

        env.Vm.IsListMode.Should().BeTrue();
        env.Vm.IsGridMode.Should().BeFalse();
        env.Vm.ListItems.Should().ContainSingle(g => g.AppId == "400");
        env.Vm.GridItems.Should().BeNull();
        env.Vm.SearchText.Should().Be("Portal");
        env.Vm.SelectedTagId.Should().Be("t-online");
        env.Handler.Requests.Should().Be(requestsBeforeSwitch);
        new SettingsService(env.SettingsDir).FixesViewMode.Should().Be(LibraryViewMode.List);

        // MyGamesOnly clears SelectedTagId and filters using pre-parsed appid set.
        env.Vm.MyGamesOnly = true;
        env.Vm.SelectedTagId.Should().BeNull();
        env.Vm.Items.Should().ContainSingle(g => g.AppId == "400");

        env.Vm.ViewMode = LibraryViewMode.Grid;
        env.Vm.GridItems.Should().ContainSingle(g => g.AppId == "400");
        env.Vm.ListItems.Should().BeNull();

        await env.Queue.StopAsync(CancellationToken.None);
    }

    // ── 3. FixesView + FixesListView + FixesDetailFlyout live UI & theme ─────

    [Fact]
    public async Task FixesView_RealTemplate_Virtualizes_ResetsHover_HandlesKeyboardAndLiveThemeSwitch()
    {
        Directory.CreateDirectory(_root);
        var env = new FixesEnv(_root, host);
        env.WriteLua(400);
        await env.Vm.LoadAsync();

        Window? window = null;
        FixesView? view = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new FixesView(env.Vm);
                window = MakeOffscreenWindow(view);
                window.Show();
                window.UpdateLayout();
                Flush();
            });
            await WaitUntilAsync(() => !env.Vm.IsLoading && env.Vm.Loaded);

            host.On(_ =>
            {
                window!.UpdateLayout();

                // Grid virtualization settings & hover reset across tab switch.
                VirtualizingPanel.GetIsVirtualizing(view!.GameScroller).Should().BeTrue();
                VirtualizingPanel.GetVirtualizationMode(view.GameScroller).Should().Be(VirtualizationMode.Recycling);
                VirtualizingPanel.GetScrollUnit(view.GameScroller).Should().Be(ScrollUnit.Pixel);
                ScrollViewer.GetCanContentScroll(view.GameScroller).Should().BeTrue();

                var cardContainer = (FrameworkElement)view.GameScroller.ItemContainerGenerator.ContainerFromIndex(0);
                cardContainer.Should().NotBeNull();
                var cardRoot = Descendant<Grid>(cardContainer, static g => g.Name == "CardRoot");
                cardRoot.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                var gridOverlay = Named<FrameworkElement>(cardRoot, "HoverOverlay");
                gridOverlay.Opacity.Should().Be(1);

                window.Content = null;
                Flush();
                window.Content = view;
                window.UpdateLayout();
                Flush();
                gridOverlay.Opacity.Should().Be(0, "tab switch must reset card hover overlay");
            });
            // Re-hosting the view raised Loaded again: wait for that reload, which collapses the list while it runs.
            await WaitUntilAsync(() => !env.Vm.IsLoading);

            host.On(_ =>
            {
                // Switch to List mode and verify list virtualization + hover reset.
                env.Vm.ViewMode = LibraryViewMode.List;
                window!.UpdateLayout();
                Flush();

                view!.GameScroller.ItemsSource.Should().BeNull();
                view.GameListView.GameList.ItemsSource.Should().NotBeNull();
                VirtualizingPanel.GetIsVirtualizing(view.GameListView.GameList).Should().BeTrue();
                VirtualizingPanel.GetVirtualizationMode(view.GameListView.GameList).Should().Be(VirtualizationMode.Recycling);
                VirtualizingPanel.GetScrollUnit(view.GameListView.GameList).Should().Be(ScrollUnit.Pixel);
                ScrollViewer.GetCanContentScroll(view.GameListView.GameList).Should().BeTrue();

                var listRow0 = RowRoot(view.GameListView.GameList, 0, "RowRoot");
                listRow0.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                var listOverlay = Named<FrameworkElement>(listRow0, "HoverOverlay");
                listOverlay.Opacity.Should().Be(1);

                window.Content = null;
                Flush();
                window.Content = view;
                window.UpdateLayout();
                Flush();
                listOverlay.Opacity.Should().Be(0, "tab switch must reset list row hover overlay");
            });
            await WaitUntilAsync(() => !env.Vm.IsLoading);

            // Enter on focused ListBoxItem opens detail flyout.
            host.On(_ =>
            {
                window!.UpdateLayout();
                var list = view!.GameListView.GameList;
                var item0 = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                RaiseKey(item0, Key.Enter);
                env.Vm.IsDetailOpen.Should().BeTrue();
            });
            await WaitUntilAsync(() => !env.Vm.IsLoadingFixes && env.Vm.Fixes.Count == 2);

            // Tag filter inside flyout + live theme switch while flyout is open + Escape handling.
            host.On(_ =>
            {
                env.Vm.SelectFixTagCommand.Execute("t-bypass");
                env.Vm.Fixes.Should().ContainSingle(f => f.Id == "fix-2");

                host.Apply(AccentPalette.Green);
                host.BrushColor("SurfaceBaseBrush").Should().Be(
                    (Color)Application.Current.TryFindResource(AccentPalette.Green.Neutrals.SurfaceBaseKey));
                host.Apply(AccentPalette.Red);
                host.Apply(AccentPalette.Amethyst);

                window!.UpdateLayout();

                // Escape closes revert confirmation first, then closes the detail flyout.
                env.Vm.IsConfirmingRevert = true;
                RaiseKey(view!, Key.Escape);
                env.Vm.IsConfirmingRevert.Should().BeFalse();
                env.Vm.IsDetailOpen.Should().BeTrue();

                RaiseKey(view!, Key.Escape);
                env.Vm.IsDetailOpen.Should().BeFalse();
            });
        }
        finally
        {
            // Close first (Unloaded cancels the load): a timed-out wait below must not leak the window
            // onto the shared STA thread.
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
                host.Apply(AccentPalette.Amethyst);
            });
            env.Vm.CancelLoad();
            try { await WaitUntilAsync(() => !env.Vm.IsLoading); }
            finally { await env.Queue.StopAsync(CancellationToken.None); }
        }
    }

    // ── 4. DownloadsView real template, virtualization, hover, CoverCache ────

    [Fact]
    public async Task DownloadsView_RealTemplate_VirtualizesQueueAndHistory_IsolatesClicks_AndLiveThemeSwitch()
    {
        Directory.CreateDirectory(_root);
        string downloadsVmSource = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "ViewModels", "DownloadsViewModel.cs"));
        downloadsVmSource.Should().NotContain("MessageBox", "DownloadsViewModel must use dark ConfirmRequest dialogs");

        string downloadsXaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "Views", "DownloadsView.xaml"));
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XDocument.Parse(downloadsXaml).Root!.Descendants(wpf + "ScrollViewer")
            .Should().BeEmpty("DownloadsView must not wrap virtualized ListBoxes in an outer ScrollViewer");

        string jpg = WriteJpeg("730.jpg", 32, 16);
        var cache = new CacheService(Path.Combine(_root, "dl-cache"));
        var covers = new CoverCache(new StubApiHandler());
        var cachedBitmap = covers.GetOrDecode(730, jpg);
        cachedBitmap.Should().NotBeNull();

        var queue = host.On(_ => new DownloadQueue(cache));
        var vm = host.On(_ => new DownloadsViewModel(queue, new ToastService(), covers));

        // Verify RaiseCounts does not emit spurious PropertyChanged when counts stay unchanged.
        int countSignals = 0;
        PropertyChangedEventHandler countSpy = (_, e) =>
        {
            if (e.PropertyName is nameof(DownloadsViewModel.HasItems)
                or nameof(DownloadsViewModel.HasHistory)
                or nameof(DownloadsViewModel.IsEmpty))
                countSignals++;
        };
        vm.PropertyChanged += countSpy;

        var items = new List<DownloadItem>();
        host.On(_ =>
        {
            items.Add(MakeQueueItem(DownloadKind.Manifest, 730, "Counter-Strike 2", DownloadStatus.Queued, jpg));
            items.Add(MakeQueueItem(DownloadKind.Depot, 400, "Portal", DownloadStatus.Downloading, jpg));
            items.Add(MakeQueueItem(DownloadKind.Depot, 620, "Portal 2", DownloadStatus.Paused, jpg));
            items.Add(MakeQueueItem(DownloadKind.DenuvoFix, 570, "Dota 2", DownloadStatus.Failed, jpg, "Checksum error"));
            items.Add(MakeQueueItem(DownloadKind.Manifest, 440, "Team Fortress 2", DownloadStatus.Completed, jpg));
            foreach (var it in items) queue.Items.Add(it);

            // Adding 4 more items when HasItems was already true shouldn't re-emit HasItems.
            countSignals.Should().Be(2, "only the first add flips HasItems and IsEmpty");

            for (int i = 0; i < 30; i++)
            {
                queue.History.Add(new DownloadHistoryEntry(new DownloadHistoryRecord(
                    $"hist-{i}", nameof(DownloadKind.Manifest), 1000 + i,
                    $"Archived Game {i}", "Source", 1024 * (i + 1),
                    i % 5 == 0 ? nameof(DownloadStatus.Failed) : nameof(DownloadStatus.Completed),
                    i % 5 == 0 ? "Network timeout" : null,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - i * 1000)));
            }
        });
        vm.PropertyChanged -= countSpy;

        Window? window = null;
        DownloadsView? view = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new DownloadsView(vm);
                window = MakeOffscreenWindow(view, width: 1000, height: 700);
                window.Show();
                window.UpdateLayout();
                Flush();

                vm.HasItems.Should().BeTrue();
                vm.HasHistory.Should().BeTrue();
                vm.IsEmpty.Should().BeFalse();

                // Both ListBoxes use true pixel recycling virtualization.
                foreach (var lb in new[] { view.QueueList, view.HistoryList })
                {
                    VirtualizingPanel.GetIsVirtualizing(lb).Should().BeTrue();
                    VirtualizingPanel.GetVirtualizationMode(lb).Should().Be(VirtualizationMode.Recycling);
                    VirtualizingPanel.GetScrollUnit(lb).Should().Be(ScrollUnit.Pixel);
                    ScrollViewer.GetCanContentScroll(lb).Should().BeTrue();
                }

                // Proves HistoryList really virtualizes: item 29 outside viewport is not realized yet.
                view.HistoryList.ItemContainerGenerator.ContainerFromIndex(29)
                    .Should().BeNull("virtualized HistoryList must not materialize all 30 items upfront");

                // Queue row CoverImage shares CoverCache's frozen bitmap.
                items[0].CoverImage.Should().BeSameAs(cachedBitmap);

                // Hover reset on QueueList row and HistoryList row across tab switch.
                var qRow0 = RowRoot(view.QueueList, 0, "RowRoot");
                var hRow0 = RowRoot(view.HistoryList, 0, "HistoryRowRoot");
                qRow0.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                hRow0.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                var qOverlay = Named<FrameworkElement>(qRow0, "HoverOverlay");
                var hOverlay = Named<FrameworkElement>(hRow0, "HoverOverlay");
                qOverlay.Opacity.Should().Be(1);
                hOverlay.Opacity.Should().Be(1);

                window.Content = null;
                Flush();
                window.Content = view;
                window.UpdateLayout();
                Flush();

                qOverlay.Opacity.Should().Be(0);
                hOverlay.Opacity.Should().Be(0);

                // Inner action button on a queue row executes cleanly and updates status/queue.
                var pauseBtn = Descendant<Wpf.Ui.Controls.Button>(
                    RowRoot(view.QueueList, 1, "RowRoot"),
                    static b => Equals(b.ToolTip, Resources.Strings.Downloads_Action_Pause));
                pauseBtn.Command!.Execute(pauseBtn.CommandParameter);
                items[1].Status.Should().Be(DownloadStatus.Paused);

                // Keyboard Delete on focused completed queue row removes it; Delete on HistoryList removes entry.
                var completedItem = items[4];
                view.QueueList.ScrollIntoView(completedItem);
                window.UpdateLayout();
                Flush();
                var qCompletedContainer = (ListBoxItem)view.QueueList.ItemContainerGenerator.ContainerFromItem(completedItem);
                qCompletedContainer.Should().NotBeNull();
                RaiseKey(qCompletedContainer!, Key.Delete);
                queue.Items.Should().NotContain(completedItem);

                var hist0 = queue.History[0];
                var hContainer0 = (ListBoxItem)view.HistoryList.ItemContainerGenerator.ContainerFromIndex(0);
                RaiseKey(hContainer0, Key.Delete);
                queue.History.Should().NotContain(hist0);

                // Live theme switch on DownloadsView.
                host.Apply(AccentPalette.Green);
                host.Apply(AccentPalette.Red);
                host.Apply(AccentPalette.Amethyst);
                window.UpdateLayout();
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                vm.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
                host.Apply(AccentPalette.Amethyst);
            });
            await queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 5. ConfirmRequest dialogs & repeated-click safety in DownloadsVm ──────

    [Fact]
    public async Task DownloadsVm_ConfirmDialogs_DepotCancelCleanup_AndRepeatedClicks()
    {
        Directory.CreateDirectory(_root);
        var cache = new CacheService(Path.Combine(_root, "dl-confirm-cache"));
        var queue = host.On(_ => new DownloadQueue(cache));
        await queue.StartAsync(CancellationToken.None);
        var vm = host.On(_ => new DownloadsViewModel(queue, new ToastService()));

        try
        {
            string outDir1 = Path.Combine(_root, "depot-keep");
            string created1 = SeedDepotOutput(outDir1, "chunk1.bin");
            var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var running1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var item1 = queue.Enqueue(new DownloadJob(
                DownloadKind.Depot, "depot:400", 400, "Portal", "Depots", null,
                async (_, _, ct) =>
                {
                    running1.TrySetResult();
                    await gate1.Task.WaitAsync(ct);
                    return new DownloadedFile(created1, "chunk1.bin");
                },
                (_, _, _) => Task.FromResult(new JobResult(true, "ok")),
                OutputPath: outDir1));
            await running1.Task.WaitAsync(Timeout);
            item1.CreatedFiles.Add(created1);

            int confirmCalls = 0;
            ConfirmRequest? lastRequest = null;
            vm.Confirm = req =>
            {
                confirmCalls++;
                lastRequest = req;
                return false;
            };

            await vm.CancelCommand.ExecuteAsync(item1);
            confirmCalls.Should().Be(1);
            lastRequest!.Title.Should().Be(Resources.Strings.Builds_Depot_CleanUp_Title);
            lastRequest.IsDanger.Should().BeTrue();
            item1.Status.Should().Be(DownloadStatus.Cancelled);
            File.Exists(created1).Should().BeTrue("declining cleanup must keep downloaded files");

            // Second depot: confirm deletion + repeated concurrent Cancel clicks never prompt twice.
            string outDir2 = Path.Combine(_root, "depot-delete");
            string created2 = SeedDepotOutput(outDir2, "chunk2.bin");
            var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var running2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var item2 = queue.Enqueue(new DownloadJob(
                DownloadKind.Depot, "depot:620", 620, "Portal 2", "Depots", null,
                async (_, _, ct) =>
                {
                    running2.TrySetResult();
                    await gate2.Task.WaitAsync(ct);
                    return new DownloadedFile(created2, "chunk2.bin");
                },
                (_, _, _) => Task.FromResult(new JobResult(true, "ok")),
                OutputPath: outDir2));
            await running2.Task.WaitAsync(Timeout);
            item2.CreatedFiles.Add(created2);

            confirmCalls = 0;
            vm.Confirm = req =>
            {
                Interlocked.Increment(ref confirmCalls);
                return true;
            };

            await Task.WhenAll(
                vm.CancelCommand.ExecuteAsync(item2),
                vm.CancelCommand.ExecuteAsync(item2));

            confirmCalls.Should().Be(1);
            item2.Status.Should().Be(DownloadStatus.Cancelled);
            File.Exists(created2).Should().BeFalse("confirming cleanup must delete created depot files");

            // ClearHistory respects ConfirmRequest (decline keeps history, confirm clears).
            queue.History.Count.Should().BeGreaterThan(0);
            vm.Confirm = _ => false;
            vm.ClearHistoryCommand.Execute(null);
            queue.History.Count.Should().BeGreaterThan(0);

            vm.Confirm = _ => true;
            vm.ClearHistoryCommand.Execute(null);
            queue.History.Should().BeEmpty();

            // Repeated Remove / Retry / Pause / Resume / RemoveHistoryEntry calls never throw.
            vm.RemoveCommand.Execute(item1);
            vm.RemoveCommand.Execute(item1);
            vm.RetryCommand.Execute(item1);
            vm.PauseCommand.Execute(item1);
            vm.ResumeCommand.Execute(item1);
            vm.RemoveHistoryEntryCommand.Execute(null);
        }
        finally
        {
            vm.Dispose();
            await queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 6. Reduced motion across FixesView & DownloadsView ───────────────────

    [Fact]
    public void Motion_FixesAndDownloads_RespectReducedMotion_WithoutTaskDelay()
    {
        host.On(_ =>
        {
            var original = Motion.AnimationsEnabledProvider;
            try
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var env = new FixesEnv(_root, host);
                var fixesView = new FixesView(env.Vm);
                var flyout = new FixesDetailFlyout();
                var cache = new CacheService(Path.Combine(_root, "motion-cache"));
                var queue = new DownloadQueue(cache);
                using var dlVm = new DownloadsViewModel(queue, new ToastService());
                var dlView = new DownloadsView(dlVm);

                Motion.AnimateEntrance(fixesView.GameListView, fromY: 8, duration: Motion.ModeSwitchDuration);
                Motion.AnimateEntrance(flyout.Panel, fromX: 24, duration: Motion.ViewTransitionDuration);
                Motion.AnimateEntrance(dlView.QueueList, fromY: 8, duration: Motion.ModeSwitchDuration);
                Motion.AnimateEntrance(dlView.HistorySection, fromY: 8, duration: Motion.ModeSwitchDuration);

                foreach (FrameworkElement el in new FrameworkElement[] { fixesView.GameListView, flyout.Panel, dlView.QueueList, dlView.HistorySection })
                {
                    el.HasAnimatedProperties.Should().BeFalse("reduced motion must not leave active animation clocks");
                    el.Opacity.Should().Be(1);
                }

                env.Vm.CancelLoad();
            }
            finally
            {
                Motion.AnimationsEnabledProvider = original;
            }
        });
    }

    // ── 7. DownloadQueue progress coalescing ─────────────────────────────────

    [Fact]
    public async Task DownloadQueue_ProgressCoalescing_NeverDropsFinalBytes()
    {
        Directory.CreateDirectory(_root);
        var cache = new CacheService(Path.Combine(_root, "coalesce-cache"));
        var queue = host.On(_ => new DownloadQueue(cache));
        await queue.StartAsync(CancellationToken.None);

        try
        {
            string dummy = Path.Combine(_root, "payload.bin");
            File.WriteAllBytes(dummy, [1, 2, 3, 4]);

            var item = queue.Enqueue(new DownloadJob(
                DownloadKind.Manifest, "manifest:999", 999, "Coalesce Game", "Source", null,
                (_, progress, _) =>
                {
                    for (int i = 1; i <= 500; i++)
                        progress.Report(new DownloadProgress(i * 1000L, 500_000L));
                    return Task.FromResult(new DownloadedFile(dummy, "payload.bin"));
                },
                (_, _, _) => Task.FromResult(new JobResult(true, "Installed"))));

            var result = await item.Completion.WaitAsync(Timeout);
            result!.Ok.Should().BeTrue();
            item.Status.Should().Be(DownloadStatus.Completed);
            item.BytesRead.Should().Be(500_000L);
            item.Percent.Should().Be(100);
            queue.History[0].Record.Bytes.Should().Be(500_000L);
        }
        finally
        {
            await queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 8. Regressions from the second-opinion audit ─────────────────────────

    [Fact]
    public void App_wires_DownloadsViewModel_confirm_and_DI_injects_CoverCache()
    {
        string app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "App.xaml.cs"));
        app.Should().MatchRegex(@"GetRequiredService<DownloadsViewModel>\(\)\.Confirm\s*=\s*confirm",
            "ClearHistory and depot cleanup fail closed without the app's dark confirm dialog");

        // The ctor's CoverCache parameter is optional; MS DI must still resolve it when registered (App does).
        var queue = host.On(_ => new DownloadQueue(new CacheService(Path.Combine(_root, "di-cache"))));
        var covers = new CoverCache(new StubApiHandler());
        using var sp = new ServiceCollection()
            .AddSingleton(covers)
            .AddSingleton(queue)
            .AddSingleton(new ToastService())
            .AddSingleton<DownloadsViewModel>()
            .BuildServiceProvider();
        var vm = host.On(_ => sp.GetRequiredService<DownloadsViewModel>());

        typeof(DownloadsViewModel).GetField("_covers", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(vm).Should().BeSameAs(covers);
    }

    [Fact]
    public async Task DownloadsVm_Cancel_that_loses_the_race_to_completion_never_offers_cleanup()
    {
        Directory.CreateDirectory(_root);
        var queue = host.On(_ => new DownloadQueue(new CacheService(Path.Combine(_root, "race-cache"))));
        await queue.StartAsync(CancellationToken.None);
        using var vm = host.On(_ => new DownloadsViewModel(queue, new ToastService()));

        try
        {
            string outDir = Path.Combine(_root, "depot-race");
            string created = SeedDepotOutput(outDir, "game.bin");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var item = queue.Enqueue(new DownloadJob(
                DownloadKind.Depot, "depot:race", 410, "Race", "Depots", null,
                async (_, _, _) =>
                {
                    running.TrySetResult();
                    await gate.Task; // ignores the token: the download finishes regardless of the cancel
                    return new DownloadedFile(created, "game.bin");
                },
                (_, _, _) => Task.FromResult(new JobResult(true, "ok")),
                OutputPath: outDir));
            await running.Task.WaitAsync(Timeout);
            item.CreatedFiles.Add(created);

            int confirmCalls = 0;
            vm.Confirm = _ => { Interlocked.Increment(ref confirmCalls); return true; };

            var cancel = vm.CancelCommand.ExecuteAsync(item);
            gate.SetResult();
            await cancel.WaitAsync(Timeout);

            item.Status.Should().Be(DownloadStatus.Completed);
            confirmCalls.Should().Be(0, "a finished download is not a partial one");
            File.Exists(created).Should().BeTrue();
        }
        finally
        {
            await queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task FixesCard_cover_with_no_source_is_marked_missing_so_recycling_stops_refetching()
    {
        Directory.CreateDirectory(_root);
        // CoverCache's folder is the real per-user one, so use an appid no machine has a cover for.
        const long Ghost = 987654321;
        var env = new FixesEnv(_root, host);
        env.Handler.ListingsJson = $$"""
            { "games": [ { "appid": "{{Ghost}}", "name": "Ghost", "header_image": "https://cdn.example.invalid/g.jpg",
                           "fixCount": 1, "tags": [] } ], "tags": [] }
            """;
        await env.Vm.LoadAsync();
        try
        {
            var card = env.Vm.Items.Single();
            // The page slice already started one resolve; this call may return early on its in-flight guard.
            await card.EnsureCoverAsync(env.Covers);

            // Every container realization re-calls EnsureCoverAsync; an unmarked miss re-downloads on each scroll.
            await WaitUntilAsync(() => env.Covers.IsKnownMissing(Ghost));
            card.CoverImage.Should().BeNull();
        }
        finally
        {
            env.Vm.CancelLoad();
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(700)]
    [InlineData(560)] // MainWindow.MinHeight
    public async Task DownloadsView_long_queue_with_history_stays_bounded_scrollable_and_virtualized(int windowHeight)
    {
        Directory.CreateDirectory(_root);
        var queue = host.On(_ => new DownloadQueue(new CacheService(Path.Combine(_root, "layout-cache"))));
        var vm = host.On(_ => new DownloadsViewModel(queue, new ToastService()));
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                for (int i = 0; i < 40; i++)
                    queue.Items.Add(MakeQueueItem(DownloadKind.Manifest, 5000 + i, $"Queued {i}", DownloadStatus.Queued, ""));
                for (int i = 0; i < 40; i++)
                {
                    queue.History.Add(new DownloadHistoryEntry(new DownloadHistoryRecord(
                        $"h-{i}", nameof(DownloadKind.Manifest), 9000 + i, $"Old {i}", "Source", 1024,
                        nameof(DownloadStatus.Completed), null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())));
                }

                var view = new DownloadsView(vm);
                window = MakeOffscreenWindow(view, width: 1000, height: windowHeight);
                window.Show();
                window.UpdateLayout();
                Flush();
                window.UpdateLayout();

                view.QueueList.ActualHeight.Should().BeLessThanOrEqualTo(360.5);
                view.HistoryList.ActualHeight.Should().BeGreaterThanOrEqualTo(100,
                    "history must stay usable even at the window's minimum height");
                view.QueueList.ItemContainerGenerator.ContainerFromIndex(39)
                    .Should().BeNull("QueueList must be measured with a finite height so it virtualizes");
                var sv = Descendant<ScrollViewer>(view.QueueList);
                sv.ExtentHeight.Should().BeGreaterThan(sv.ViewportHeight, "the capped queue must scroll, not clip");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                vm.Dispose();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await queue.StopAsync(CancellationToken.None);
        }
    }

    // ── 9. "Make your fix" educational guide overlay ─────────────────────────

    [Theory]
    [InlineData(560)]
    [InlineData(760)]
    public void MakeFixOverlay_opens_copies_template_handles_clipboard_errors_and_fits_responsive_heights(int height)
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        FixesEnv? env = null;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var compiledOverlay = CompiledBaml.LoadView("Views/FixesMakeFixOverlay.xaml");
                compiledOverlay.Measure(new Size(960, height));
                compiledOverlay.Arrange(new Rect(0, 0, 960, height));
                compiledOverlay.DesiredSize.Height.Should().BeGreaterThan(0);

                env = new FixesEnv(_root, host);
                string? copied = null;
                env.Vm.SetClipboardText = text => copied = text;

                var view = new FixesView(env.Vm);
                window = MakeOffscreenWindow(view, width: 760, height: height);
                window.Show();
                Flush();
                window.UpdateLayout();

                view.MakeFixOverlay.Visibility.Should().Be(Visibility.Collapsed);
                view.MakeFixButton.Command!.Execute(null);
                Flush();
                window.UpdateLayout();

                env.Vm.IsMakeFixOpen.Should().BeTrue();
                view.MakeFixOverlay.Visibility.Should().Be(Visibility.Visible);
                view.MakeFixOverlay.Dialog.ActualHeight.Should().BeLessThanOrEqualTo(height);

                // Modal scrim blocks shell shortcuts
                var scrim = Application.Current.FindResource("ScrimBrush");
                var soft = Application.Current.FindResource("ScrimSoftBrush");
                MainWindow.HasOpenOverlay(view, scrim, soft).Should().BeTrue();

                // Click Copy submission template -> copies clean Markdown (no URLs) + shows polite inline confirmation
                view.MakeFixOverlay.CopyTemplateButton.Command!.Execute(null);
                Flush();
                window.UpdateLayout();

                copied.Should().NotBeNull();
                copied.Should().Contain("App ID");
                copied.Should().Contain("SHA-256");
                copied.Should().Contain("ArthurS357/LuaTools-Catalog");
                copied.Should().NotContain("http://").And.NotContain("https://");
                env.Vm.MakeFixCopyFailed.Should().BeFalse();
                view.MakeFixOverlay.CopyFeedbackText.Visibility.Should().Be(Visibility.Visible);
                view.MakeFixOverlay.CopyFeedbackText.Text.Should().Be(LuaToolsGui.Resources.Strings.Fixes_MakeFix_Copied);
                System.Windows.Automation.AutomationProperties.GetLiveSetting(view.MakeFixOverlay.CopyFeedbackText)
                    .Should().Be(System.Windows.Automation.AutomationLiveSetting.Polite);

                // Clipboard COMException never crashes and surfaces inline warning feedback
                env.Vm.SetClipboardText = _ => throw new COMException("Clipboard locked", unchecked((int)0x800401D0));
                view.MakeFixOverlay.CopyTemplateButton.Command!.Execute(null);
                Flush();
                window.UpdateLayout();

                env.Vm.MakeFixCopyFailed.Should().BeTrue();
                view.MakeFixOverlay.CopyFeedbackText.Text.Should().Be(LuaToolsGui.Resources.Strings.Fixes_MakeFix_CopyFailed);
                view.MakeFixOverlay.CopyFeedbackText.Visibility.Should().Be(Visibility.Visible);

                // Close button closes overlay cleanly and reopens resetting prior feedback
                view.MakeFixOverlay.CloseGuideButton.Command!.Execute(null);
                Flush();
                window.UpdateLayout();

                env.Vm.IsMakeFixOpen.Should().BeFalse();
                view.MakeFixOverlay.Visibility.Should().Be(Visibility.Collapsed);
                MainWindow.HasOpenOverlay(view, scrim, soft).Should().BeFalse();

                view.MakeFixButton.Command!.Execute(null);
                Flush();
                env.Vm.MakeFixCopyFailed.Should().BeFalse();
                env.Vm.MakeFixCopyFeedback.Should().BeNull();

                // Clicking dark backdrop closes guide
                view.MakeFixOverlay.Backdrop.RaiseEvent(
                    new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    {
                        RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                    });
                Flush();
                env.Vm.IsMakeFixOpen.Should().BeFalse();
            });
        }
        finally
        {
            host.On(_ =>
            {
                env?.Vm.CancelLoad();
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void Escape_closes_MakeFixOverlay_before_clearing_search_and_restores_button_focus()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        FixesEnv? env = null;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                env = new FixesEnv(_root, host);
                var view = new FixesView(env.Vm);
                window = MakeOffscreenWindow(view, width: 960, height: 760);
                window.Show();
                Flush();
                window.UpdateLayout();

                env.Vm.SearchText = "portal";
                view.SearchBox.Focus();
                view.MakeFixButton.Command!.Execute(null);
                Flush();
                window.UpdateLayout();

                env.Vm.IsMakeFixOpen.Should().BeTrue();
                view.MakeFixOverlay.CloseGuideButton.IsKeyboardFocusWithin.Should()
                    .BeTrue("opening the modal must move focus inside it, off the page behind the scrim");
                KeyboardNavigation.GetTabNavigation(view.MakeFixOverlay.Dialog).Should()
                    .Be(KeyboardNavigationMode.Cycle, "Tab must not walk out of the modal onto the page behind it");
                RaiseKey(view, Key.Escape);
                Flush();
                window.UpdateLayout();

                env.Vm.IsMakeFixOpen.Should().BeFalse("Escape must close the guide overlay");
                env.Vm.SearchText.Should().Be("portal", "closing the overlay must not clear the background search");
                view.MakeFixButton.IsKeyboardFocusWithin.Should().BeTrue("focus should return to MakeFixButton on close");

                // Leaving the page (a sidebar click is not blocked by the scrim) must not strand the guide
                // open with focus outside it when the page comes back.
                view.MakeFixButton.Command!.Execute(null);
                Flush();
                env.Vm.IsMakeFixOpen.Should().BeTrue();
                window.Content = null;
                Flush();
                env.Vm.IsMakeFixOpen.Should().BeFalse("navigating away closes the guide");
            });
        }
        finally
        {
            host.On(_ =>
            {
                env?.Vm.CancelLoad();
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    // ── 10. Fixes sort, clear search & filter counter parity ─────────────────

    [Fact]
    public async Task FixesVm_and_FixesView_sort_clear_button_and_filter_counter_update_live()
    {
        Directory.CreateDirectory(_root);
        var env = new FixesEnv(_root, host);
        env.WriteLua(400);
        await env.Vm.LoadAsync();

        // Deterministic sort parity (InstalledFirst, NameAsc, NameDesc, AppId) + numeric AppId tie-breaker.
        var installedLater = new FixGameCardVm(new Models.DenuvoGameListing { AppId = "730", Name = "Beta" }) { IsInstalled = true };
        var sameA = new FixGameCardVm(new Models.DenuvoGameListing { AppId = "500", Name = "Same" }) { IsInstalled = false };
        var sameB = new FixGameCardVm(new Models.DenuvoGameListing { AppId = "100", Name = "Same" }) { IsInstalled = false };
        var alpha = new FixGameCardVm(new Models.DenuvoGameListing { AppId = "200", Name = "Alpha" }) { IsInstalled = false };
        FixGameCardVm[] sample = [sameA, installedLater, sameB, alpha];

        FixesViewModel.SortGames(sample, FixesViewModel.InstalledFirstOption)
            .Select(g => g.AppId).Should().Equal("730", "200", "100", "500");
        FixesViewModel.SortGames(sample, FixesViewModel.NameAscOption)
            .Select(g => g.AppId).Should().Equal("200", "730", "100", "500");
        FixesViewModel.SortGames(sample, FixesViewModel.NameDescOption)
            .Select(g => g.AppId).Should().Equal("100", "500", "730", "200");
        FixesViewModel.SortGames(sample, FixesViewModel.AppIdOption)
            .Select(g => g.AppId).Should().Equal("100", "200", "500", "730");

        Window? window = null;
        FixesView? view = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new FixesView(env.Vm);
                window = MakeOffscreenWindow(view, width: 960, height: 700);
                window.Show();
                window.UpdateLayout();
                Flush();
            });
            await WaitUntilAsync(() => !env.Vm.IsLoading && env.Vm.Loaded);

            host.On(_ =>
            {
                window!.UpdateLayout();

                view!.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);
                view.SortPicker.Items.Count.Should().Be(env.Vm.SortOptions.Count);
                env.Vm.SelectedSort.Should().Be(FixesViewModel.InstalledFirstOption);
                System.Windows.Automation.AutomationProperties.GetName(view.ClearSearchButton)
                    .Should().Be(LuaToolsGui.Resources.Strings.Common_ClearSearch);

                // Sort switcher updates visible cards deterministically.
                env.Vm.SelectedSort = FixesViewModel.NameDescOption;
                window.UpdateLayout();
                env.Vm.GridItems!.Select(g => g.AppId).Should().Equal("620", "400");

                env.Vm.SelectedSort = FixesViewModel.AppIdOption;
                window.UpdateLayout();
                env.Vm.GridItems!.Select(g => g.AppId).Should().Equal("400", "620");

                // Search reveals ClearSearchButton (x) and FilterCountBadge ("1 / 2").
                env.Vm.SearchText = "620";
                window.UpdateLayout();
                view.ClearSearchButton.Visibility.Should().Be(Visibility.Visible);
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Visible);
                env.Vm.FilterCountText.Should().Be("1 / 2");

                // Clicking ClearSearchButton restores full list and hides badge when no other filter is active.
                view.ClearSearchButton.Command!.Execute(null);
                window.UpdateLayout();
                env.Vm.SearchText.Should().BeEmpty();
                view.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);
                env.Vm.GridItems!.Should().HaveCount(2);

                // Tag filter and MyGamesOnly keep FilterCountBadge visible and synchronized.
                env.Vm.SelectTagCommand.Execute("t-bypass");
                window.UpdateLayout();
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Visible);
                env.Vm.FilterCountText.Should().Be("1 / 2");

                env.Vm.MyGamesOnly = true;
                window.UpdateLayout();
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Visible);
                env.Vm.FilterCountText.Should().Be("1 / 2");
                env.Vm.GridItems!.Should().ContainSingle(g => g.AppId == "400");

                // Preserves ISearchFocusable (Ctrl+K focus + Esc clear).
                view.FocusSearch();
                env.Vm.SearchText = "portal";
                window.UpdateLayout();
                RaiseKey(view.SearchBox, Key.Escape);
                env.Vm.SearchText.Should().BeEmpty();
                env.Vm.MyGamesOnly.Should().BeTrue("Esc clears search without clearing MyGamesOnly");

                // Disable MyGamesOnly returns to full list and hides counter.
                env.Vm.MyGamesOnly = false;
                window.UpdateLayout();
                view.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);
                env.Vm.GridItems!.Should().HaveCount(2);
            });
        }
        finally
        {
            host.On(_ =>
            {
                env.Vm.CancelLoad();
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

    private static string SeedDepotOutput(string outDir, string fileName)
    {
        Directory.CreateDirectory(Path.Combine(outDir, ".DepotDownloader"));
        string created = Path.Combine(outDir, fileName);
        File.WriteAllBytes(created, [0x41, 0x42, 0x43]);
        return created;
    }

    private string WriteJpeg(string name, int width, int height)
    {
        string path = Path.Combine(_root, name);
        host.On(_ =>
        {
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, new byte[width * height * 4], width * 4);
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            encoder.Save(fs);
        });
        return path;
    }

    private static DownloadItem MakeQueueItem(
        DownloadKind kind, long appId, string title, DownloadStatus status, string coverPath, string? message = null)
    {
        var job = new DownloadJob(
            kind, $"{kind}:{appId}:{status}", appId, title, "Source", coverPath,
            (_, _, _) => Task.FromException<DownloadedFile>(new OperationCanceledException()),
            (_, _, _) => Task.FromResult(new JobResult(false, "noop")));
        var item = new DownloadItem(job)
        {
            Status = status,
            Message = message,
        };
        if (status is DownloadStatus.Downloading or DownloadStatus.Paused)
            item.ApplySample(512, 2048);
        return item;
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

    private static Window MakeOffscreenWindow(UIElement content, double width = 1200, double height = 900) => new()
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

    private static FrameworkElement RowRoot(ListBox list, int index, string rootName)
    {
        var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
        container.Should().NotBeNull($"row {index} should be realized");
        return Named<FrameworkElement>(container, rootName);
    }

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
