using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Covers the Manage 4-scope confirmation ViewModel, the Depots full-width 2-state ViewModel
/// and 3-scope removal flow, regression protection against resurrecting a deleted live .lua,
/// and loose-XAML resource/layout smoke checks for the redesigned Depots and cleanup views.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class GameCleanupAndDepotsUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-ui-cleanup-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private sealed class StubOfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class RecordingToast : ToastService
    {
        public List<(string Title, string Message, bool Error)> Shown { get; } = [];

        public override void Show(string title, string message, bool error = false, TimeSpan? duration = null) =>
            Shown.Add((title, message, error));
    }

    private sealed class Env : IDisposable
    {
        public string Dir { get; }
        public string SteamRoot { get; }
        public string PlugDir { get; }
        public string DepotDir { get; }
        public string CommonDir { get; }
        public string BackupDir { get; }

        public SettingsService Settings { get; }
        public CacheService Cache { get; }
        public SteamService Steam { get; }
        public SteamLibraryService Library { get; }
        public LuaVault Vault { get; }
        public RecordingToast Toast { get; }
        public GameCleanupService Cleanup { get; }
        public ManageViewModel ManageVm { get; }
        public BuildsViewModel BuildsVm { get; }
        public LuaInstaller Installer { get; }

        public Env(string root, ThemeHost host)
        {
            Dir = root;
            SteamRoot = Path.Combine(root, "Steam");
            PlugDir = Path.Combine(SteamRoot, "config", "stplug-in");
            DepotDir = Path.Combine(SteamRoot, "depotcache");
            CommonDir = Path.Combine(SteamRoot, "steamapps", "common");
            BackupDir = Path.Combine(root, "BackupManifest");

            Directory.CreateDirectory(PlugDir);
            Directory.CreateDirectory(DepotDir);
            Directory.CreateDirectory(CommonDir);
            Directory.CreateDirectory(BackupDir);

            Settings = new SettingsService(Path.Combine(root, "settings"))
            {
                SteamPathOverride = SteamRoot,
                ManifestBackupFolder = BackupDir,
            };
            Cache = new CacheService(Path.Combine(root, "cache"));
            Steam = new SteamService(Settings);
            Library = new SteamLibraryService(Steam);
            Vault = new LuaVault(() => Steam.StPlugInDir, Path.Combine(root, "vault"));
            Toast = new RecordingToast();

            Cleanup = new GameCleanupService(
                () => Steam.StPlugInDir,
                () => Steam.DepotCacheDir,
                Library,
                Vault,
                Cache,
                () => Settings.ManifestBackupFolder,
                () => null,
                () => false,
                isAppBusy: id => IsBusy(id));

            var handler = new StubOfflineHandler();
            var appList = new SteamAppListCache(Path.Combine(root, "applist.json"), handler);
            var appInfo = new SteamAppInfoCache(Cache, handler, Path.Combine(root, "details"));
            var covers = new CoverCache(handler);
            var depotInfo = new SteamDepotInfo(handler);
            var gh = new GithubProxy(handler);
            var auth = new AuthService(handler, Path.Combine(root, "auth.dat"));
            var notice = new InsecureTransportNotice(Settings, Toast);
            var api = new LuaToolsApiClient(auth, appInfo, covers, notice, Settings);
            var hubcap = new HubcapService(handler, TimeSpan.FromSeconds(5));
            var installer = Installer = new LuaInstaller(Steam, Settings, Cache, Vault);
            var depotTool = new DepotDownloaderService(gh, Steam, auth, Cache, api, installer);
            var backupSvc = new Services.Backups.ManifestBackupService(Settings, Steam, installer, appList, Toast);
            var queue = host.On(_ => new DownloadQueue(Cache));
            var jobs = new ManifestJobFactory(api, hubcap, Settings, installer, Cache, covers, depotTool, Toast, backupSvc);

            var steamless = new SteamlessService(gh, Library, depotInfo);
            var launcher = new SteamGameLauncher(Steam, Library);

            // No Confirm wired: the restart-Steam offer is declined, so Steam is never touched.
            ManageVm = new ManageViewModel(
                Steam, appList, appInfo, covers, Toast, Settings, steamless, launcher, Library, Vault, Cleanup);
            BuildsVm = new BuildsViewModel(
                Steam, Vault, appList, appInfo, covers, depotInfo, depotTool, Toast, Settings, queue, jobs, Cleanup,
                installer: installer);
        }

        /// <summary>The busy probe <see cref="Cleanup"/> asks (download/install/backup in flight); tests flip it.</summary>
        public Func<long, bool> IsBusy { get; set; } = static _ => false;

        /// <summary>Records every restart-Steam offer and declines it (Steam is never restarted).</summary>
        public static Func<ConfirmRequest, bool> DeclineRestart(Action onRestartOffered) => r =>
        {
            if (r == BuildsViewModel.RestartSteamRequest) onRestartOffered();
            return false;
        };

        public void WriteLua(long appId, string text) =>
            File.WriteAllText(Path.Combine(PlugDir, $"{appId}.lua"), text);

        public void WriteAcf(long appId, string installDir, long sizeOnDisk, params long[] depots)
        {
            string steamApps = Path.Combine(SteamRoot, "steamapps");
            Directory.CreateDirectory(steamApps);
            string depotsBlock = string.Join(
                "\n",
                depots.Select(d => $"\t\t\"{d}\"\n\t\t{{\n\t\t\t\"manifest\"\t\t\"111\"\n\t\t}}"));
            File.WriteAllText(
                Path.Combine(steamApps, $"appmanifest_{appId}.acf"),
                $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"installdir\"\t\t\"{installDir}\"\n\t\"SizeOnDisk\"\t\t\"{sizeOnDisk}\"\n\t\"InstalledDepots\"\n\t{{\n{depotsBlock}\n\t}}\n}}");
            Directory.CreateDirectory(Path.Combine(CommonDir, installDir));
        }

        public void Dispose() { }
    }

    private Env NewEnv() => new(_root, host);

    // ── GameCleanupDialogViewModel ────────────────────────────────────────────

    [Fact]
    public async Task DialogVm_ManageMode_Enables4ScopesWhenInstalled_AndDisablesGameOnlyWhenNotInstalled()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)\naddappid(401, 1, \"k\")");
        env.WriteAcf(400, "Portal", 1_048_576, 401);

        var vm = new GameCleanupDialogViewModel(env.Cleanup);
        await vm.LoadAsync(400, "Portal", GameCleanupDialogMode.Manage);

        vm.ShowGameOnlyOption.Should().BeTrue();
        vm.ShowEverythingOption.Should().BeTrue();
        vm.ShowManifestsOnlyOption.Should().BeFalse();
        vm.CanSelectGameOnly.Should().BeTrue();
        vm.CanSelectLuaOnly.Should().BeTrue();
        vm.CanSelectLuaAndManifests.Should().BeTrue();
        vm.CanSelectEverything.Should().BeTrue();
        vm.SelectedScope.Should().Be(GameCleanupScope.LuaOnly);
        vm.ShowSizeLine.Should().BeTrue();
        vm.SizeLabel.Should().NotBeNullOrEmpty();

        // Now inspect an uninstalled game with only an active lua
        env.WriteLua(620, "addappid(620)");
        await vm.LoadAsync(620, "Portal 2", GameCleanupDialogMode.Manage);
        vm.CanSelectGameOnly.Should().BeFalse();
        vm.CanSelectLuaOnly.Should().BeTrue();
        vm.ShowSizeLine.Should().BeFalse();
    }

    [Fact]
    public async Task DialogVm_DepotsMode_NoActiveLua_DefaultsToManifestsOnly_AndBlocksStayOpenWithError()
    {
        using var env = NewEnv();
        env.Vault.SaveText(400, "addappid(400)\naddappid(401, 1, \"k\")", "SavedBuild");

        var vm = new GameCleanupDialogViewModel(env.Cleanup);
        await vm.LoadAsync(400, "Portal", GameCleanupDialogMode.Depots);

        vm.ShowManifestsOnlyOption.Should().BeTrue();
        vm.ShowGameOnlyOption.Should().BeFalse();
        vm.CanSelectLuaOnly.Should().BeFalse();
        vm.CanSelectManifestsOnly.Should().BeTrue();
        vm.SelectedScope.Should().Be(GameCleanupScope.ManifestsOnly);

        // Lock a sibling lua so CleanAsync returns UnreadableSiblingLua (blocked)
        string locked = Path.Combine(env.PlugDir, "999.lua");
        File.WriteAllText(locked, "addappid(999)");
        using var lockStream = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        bool? closedWith = null;
        vm.CloseWith = ok => closedWith = ok;
        await vm.ConfirmCleanupCommand.ExecuteAsync(null);

        closedWith.Should().BeNull("a blocked cleanup must keep the confirmation dialog open with explanation");
        vm.ErrorMessage.Should().Be(Resources.Strings.Cleanup_Err_UnreadableSibling);
        vm.IsRemoving.Should().BeFalse();
    }

    [Fact]
    public async Task DialogVm_SuccessfulCleanup_ReleasesRemovingLockBeforeClosing()
    {
        // Regression: CloseWith(true) used to run while IsRemoving was still true, and the window's Closing
        // handler cancels every close in that state — a finished cleanup left its dialog stuck open.
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");

        var vm = new GameCleanupDialogViewModel(env.Cleanup);
        await vm.LoadAsync(400, "Portal", GameCleanupDialogMode.Manage);

        bool? removingWhenClosed = null;
        bool? closedWith = null;
        vm.CloseWith = ok => (closedWith, removingWhenClosed) = (ok, vm.IsRemoving);
        await vm.ConfirmCleanupCommand.ExecuteAsync(null);

        closedWith.Should().BeTrue();
        removingWhenClosed.Should().BeFalse("the dialog's Closing handler refuses to close while IsRemoving is true");
        vm.Result!.LuaDeleted.Should().BeTrue();
    }

    // ── ManageViewModel ───────────────────────────────────────────────────────

    [Fact]
    public async Task ManageVm_ApplyCleanupResult_UpdatesTileOrRemovesIt_AndLockPreventsClosingDetail()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteAcf(400, "Portal", 128);

        await env.ManageVm.LoadAsync();
        env.ManageVm.Items.Should().ContainSingle(t => t.AppId == 400);
        var tile = env.ManageVm.Items[0];
        tile.IsInstalled = true;

        bool restarted = false;
        env.ManageVm.Confirm = Env.DeclineRestart(() => restarted = true);

        // While IsRemoving is true, CloseDetailCommand cannot close the flyout.
        await env.ManageVm.OpenDetailCommand.ExecuteAsync(tile);
        env.ManageVm.IsRemoving = true;
        env.ManageVm.CloseDetailCommand.CanExecute(null).Should().BeFalse();
        env.ManageVm.IsRemoving = false;

        // Deleting only game files removes the ACF first, then ApplyCleanupResult clears install state without removing the tile.
        var gameResult = await env.Cleanup.CleanAsync(400, GameCleanupScope.GameFilesOnly);
        await env.ManageVm.ApplyCleanupResultAsync(tile, gameResult);
        tile.IsInstalled.Should().BeFalse();
        tile.InstallState.Should().Be(SteamGameInstallState.NotInstalled);
        env.ManageVm.Items.Should().Contain(tile);
        restarted.Should().BeTrue();

        // Deleting lua removes the tile from Manage.
        var luaResult = await env.Cleanup.CleanAsync(400, GameCleanupScope.LuaOnly);
        await env.ManageVm.ApplyCleanupResultAsync(tile, luaResult);
        env.ManageVm.Items.Should().BeEmpty();
    }

    // ── BuildsViewModel (Depots Redesign + Cleanup Regression) ────────────────

    [Fact]
    public void BuildsVm_GridAndDetailNavigation_Filters_AndLegacyPageSize10Normalization()
    {
        using var env = NewEnv();
        env.Settings.BuildsPageSize.Should().Be(10);
        env.BuildsVm.SelectedPageSize.Should().Be("24");
        env.BuildsVm.PageSizeOptions.Should().Contain("All");
        env.Settings.BuildsPageSize.Should().Be(10, "normalizing in memory must not overwrite persisted settings on construction");

        var activeGame = new LuaTileViewModel(400, Path.Combine(env.PlugDir, "400.lua"), DateTime.UtcNow, "Portal", false)
        {
            HasActiveLua = true,
            HasStoredBuilds = true,
            SavedBuildsOnly = false,
            VariantCount = 2,
        };
        var vaultOnlyGame = new LuaTileViewModel(620, Path.Combine(env.PlugDir, "620.lua"), DateTime.UtcNow, "Portal 2", false)
        {
            HasActiveLua = false,
            HasStoredBuilds = true,
            SavedBuildsOnly = true,
            VariantCount = 1,
        };
        var luaOnlyGame = new LuaTileViewModel(730, Path.Combine(env.PlugDir, "730.lua"), DateTime.UtcNow, "Counter-Strike 2", false)
        {
            HasActiveLua = true,
            HasStoredBuilds = false,
            SavedBuildsOnly = false,
            VariantCount = 0,
        };
        var games = new[] { activeGame, vaultOnlyGame, luaOnlyGame };

        BuildsViewModel.FilterGames(games, "", BuildsQuickFilter.All).Should().HaveCount(3);
        BuildsViewModel.FilterGames(games, "", BuildsQuickFilter.WithStoredBuilds).Should().Equal(activeGame, vaultOnlyGame);
        BuildsViewModel.FilterGames(games, "", BuildsQuickFilter.WithoutActiveLua).Should().Equal(vaultOnlyGame);
        BuildsViewModel.FilterGames(games, "620", BuildsQuickFilter.All).Should().Equal(vaultOnlyGame);

        env.BuildsVm.IsShowingGrid.Should().BeTrue();
        env.BuildsVm.IsShowingDetail.Should().BeFalse();

        env.BuildsVm.OpenGameCommand.Execute(activeGame);
        env.BuildsVm.IsShowingGrid.Should().BeFalse();
        env.BuildsVm.IsShowingDetail.Should().BeTrue();

        env.BuildsVm.IsRemoving = true;
        env.BuildsVm.BackToGridCommand.CanExecute(null).Should().BeFalse();
        env.BuildsVm.IsRemoving = false;

        env.BuildsVm.BackToGridCommand.Execute(null);
        env.BuildsVm.IsShowingGrid.Should().BeTrue();
        env.BuildsVm.IsShowingDetail.Should().BeFalse();
    }

    [Fact]
    public async Task BuildsVm_SelectAppAsync_OpensDetailEvenWhenFiltered_AndRefreshDoesNotResurrectDeletedLua()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)\naddappid(401, 1, \"k\")");
        env.Vault.SaveText(400, "addappid(400)\naddappid(401, 1, \"k\")", "PreservedPreset");

        await env.BuildsVm.LoadAsync();
        env.BuildsVm.SearchText = "unmatched-filter-query";
        env.BuildsVm.QuickFilter = BuildsQuickFilter.WithoutActiveLua;

        await env.BuildsVm.SelectAppAsync(400);
        env.BuildsVm.IsShowingDetail.Should().BeTrue();
        env.BuildsVm.ActiveGame.Should().NotBeNull();
        env.BuildsVm.ActiveGame!.AppId.Should().Be(400);
        env.BuildsVm.SearchText.Should().BeEmpty();
        env.BuildsVm.QuickFilter.Should().Be(BuildsQuickFilter.All);

        // Regression test: removing only the .lua must NOT let RefreshVariants/ApplyBuildIfNothingLive recreate 400.lua.
        var luaResult = await env.Cleanup.CleanAsync(400, GameCleanupScope.LuaOnly);
        luaResult.LuaDeleted.Should().BeTrue();

        bool buildsRestartOffered = false;
        env.BuildsVm.Confirm = Env.DeclineRestart(() => buildsRestartOffered = true);
        await env.BuildsVm.ApplyCleanupResultAsync(env.BuildsVm.ActiveGame!, luaResult);
        buildsRestartOffered.Should().BeTrue();
        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeFalse(
            "RefreshVariants must not resurrect a deliberately deleted live .lua from LuaVault");
        env.BuildsVm.ActiveGame!.SavedBuildsOnly.Should().BeTrue();
        env.BuildsVm.ActiveGame!.HasStoredBuilds.Should().BeTrue();
    }

    [Fact]
    public async Task BuildsVm_RemoveGame_ConfirmsThroughDarkDialogSeam_AndNeverTouchesTheBackupVault()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        string loose = Path.Combine(env.PlugDir, "400_777.lua");
        File.WriteAllText(loose, "addappid(400)\n-- build 777");
        env.Vault.SaveText(400, "addappid(400)\n-- saved", "Saved");

        string backupZip = Path.Combine(env.BackupDir, "400", "400.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(backupZip)!);
        File.WriteAllBytes(backupZip, [1, 2, 3, 4]);
        string vaultAppDir = Path.Combine(env.Dir, "vault", "400");

        await env.BuildsVm.LoadAsync();
        var tile = env.BuildsVm.Items.Single(g => g.AppId == 400);

        (string Name, long AppId)? asked = null;
        env.BuildsVm.ConfirmRemoveGame = (name, appId) => { asked = (name, appId); return false; };
        env.BuildsVm.RemoveGameCommand.Execute(tile);

        asked.Should().Be((tile.Name, 400L));
        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue("Cancel must delete nothing");
        File.Exists(loose).Should().BeTrue();
        Directory.Exists(vaultAppDir).Should().BeTrue();

        env.BuildsVm.ConfirmRemoveGame = (_, _) => true;
        env.BuildsVm.RemoveGameCommand.Execute(tile);

        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeFalse();
        File.Exists(loose).Should().BeFalse();
        Directory.Exists(vaultAppDir).Should().BeFalse();
        File.ReadAllBytes(backupZip).Should().Equal([1, 2, 3, 4]);
        env.BuildsVm.Items.Should().NotContain(g => g.AppId == 400);
    }

    [Fact]
    public void ForgetGame_JunctionInsideVaultFolder_NeverReachesTheBackupVault()
    {
        using var env = NewEnv();
        env.Vault.SaveText(400, "addappid(400)", "Saved");
        string backupZip = Path.Combine(env.BackupDir, "400", "400.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(backupZip)!);
        File.WriteAllBytes(backupZip, [9, 8, 7]);
        string trap = Path.Combine(env.Dir, "vault", "400", "trap");
        DirectoryJunction.Create(trap, env.BackupDir).Should().BeTrue();

        try
        {
            // Today Windows refuses the recursive delete at the junction (Failed, the safe direction). Whatever
            // the outcome, nothing behind the link may be touched.
            env.Vault.ForgetGame(400);
            File.ReadAllBytes(backupZip).Should().Equal([9, 8, 7]);
        }
        finally
        {
            if (DirectoryJunction.Exists(trap)) DirectoryJunction.Remove(trap);
        }
    }

    [Fact]
    public async Task BuildsVm_RemoveGame_WithoutConfirmSeam_DeletesNothing()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        await env.BuildsVm.LoadAsync();

        env.BuildsVm.RemoveGameCommand.Execute(env.BuildsVm.Items.Single(g => g.AppId == 400));

        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue();
    }

    /// <summary>Audit 1.10.6 follow-up: removing a game on Depots deletes its live lua like the store-page
    /// /remove does, so Home and Manage must hear about it through the same <c>Removed</c> event.</summary>
    [Fact]
    public async Task BuildsVm_RemoveGame_TellsTheAppTheGameLeft()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        var removed = new List<long>();
        env.Installer.Removed += removed.Add;
        await env.BuildsVm.LoadAsync();
        env.BuildsVm.ConfirmRemoveGame = (_, _) => true;

        env.BuildsVm.RemoveGameCommand.Execute(env.BuildsVm.Items.Single(g => g.AppId == 400));

        removed.Should().Equal(400L);
    }

    [Fact]
    public async Task BuildsVm_RemoveGame_DeclinedOrBlocked_AnnouncesNothing()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        var removed = new List<long>();
        env.Installer.Removed += removed.Add;
        await env.BuildsVm.LoadAsync();
        var tile = env.BuildsVm.Items.Single(g => g.AppId == 400);

        env.BuildsVm.ConfirmRemoveGame = (_, _) => false;
        env.BuildsVm.RemoveGameCommand.Execute(tile);
        env.IsBusy = static _ => true;
        env.BuildsVm.ConfirmRemoveGame = (_, _) => true;
        env.BuildsVm.RemoveGameCommand.Execute(tile);

        removed.Should().BeEmpty("nothing was deleted, so nothing left");
    }

    [Fact]
    public void A_removal_counts_as_the_game_leaving_only_when_the_live_lua_was_deleted()
    {
        BuildsViewModel.LiveLuaDeleted(new GameRemoval.Removed(Live: true, LooseBuilds: 0, Vault: false)).Should().BeTrue();
        BuildsViewModel.LiveLuaDeleted(new GameRemoval.Failed("locked", new GameRemoval.Removed(true, 0, false))).Should().BeTrue("a partial purge still deleted it");
        BuildsViewModel.LiveLuaDeleted(new GameRemoval.Removed(Live: false, LooseBuilds: 2, Vault: true)).Should().BeFalse("saved builds are not in Home or Manage");
        BuildsViewModel.LiveLuaDeleted(new GameRemoval.Failed("locked", null)).Should().BeFalse();
        BuildsViewModel.LiveLuaDeleted(new GameRemoval.NothingToRemove()).Should().BeFalse();
    }

    // ── Live WPF Resource & Layout Smoke Tests ────────────────────────────────

    [Theory]
    [InlineData("BuildsView")]
    [InlineData("BuildsDetailPane")]
    [InlineData("GameCleanupDialog")]
    [InlineData("RemoveGameDialog")]
    public void Redesigned_Depots_and_cleanup_XAML_parse_measure_and_arrange_against_app_resources(string name)
    {
        host.On(_ =>
        {
            var element = CompiledBaml.LoadView($"Views/{name}.xaml"); // the compiled BAML the exe loads
            element.Measure(new Size(1100, 900));
            element.Arrange(new Rect(0, 0, 1100, 900));
            if (element is not Window)
                element.DesiredSize.Height.Should().BeGreaterThan(0);
        });
    }

    // ── 1.8.9: dark confirm hooks (Depots + Manage) and the download-queue busy probe ──

    [Fact]
    public async Task Depots_apply_takes_the_snapshot_first_and_still_switches_when_it_fails()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)");
        var preset = env.Vault.SaveText(400, "addappid(400)\n-- older preset", "Older")!;
        await env.BuildsVm.LoadAsync();
        await env.BuildsVm.SelectAppAsync(400);
        env.BuildsVm.SelectedVariant = env.BuildsVm.Variants.Single(v => v.Hash == preset.Hash);
        string live = Path.Combine(env.PlugDir, "400.lua");
        var calls = new List<(long AppId, string Reason, string LiveAtSnapshot)>();
        env.BuildsVm.TakeSnapshot = (appId, _, reason, _) =>
        {
            calls.Add((appId, reason, File.ReadAllText(live)));
            return Task.FromResult(false);
        };

        await env.BuildsVm.ApplyCommand.ExecuteAsync(null);

        calls.Should().ContainSingle();
        calls[0].AppId.Should().Be(400);
        calls[0].LiveAtSnapshot.Should().NotContain("older preset", "the snapshot sees the lua before the switch");
        File.ReadAllText(live).Should().Contain("older preset", "a failed snapshot never blocks the switch");
        env.Toast.Shown.Should().Contain(t => t.Error && t.Message == Resources.Strings.Snapshot_Failed);
    }

    [Fact]
    public async Task Depots_compare_shows_preset_and_vault_differences_and_Esc_closes_it_before_the_detail()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)\naddappid(401)");
        var preset = env.Vault.SaveText(400, "addappid(400)\naddappid(402)", "Older")!;
        await env.BuildsVm.LoadAsync();
        await env.BuildsVm.SelectAppAsync(400);
        env.BuildsVm.CanCompare.Should().BeFalse("nothing staged yet");
        env.BuildsVm.HasVaultCompare.Should().BeFalse("no manifest vault wired");
        env.BuildsVm.SelectedVariant = env.BuildsVm.Variants.Single(v => v.Hash == preset.Hash);
        env.BuildsVm.CanCompare.Should().BeTrue();

        env.BuildsVm.CompareSelectedCommand.Execute(null);
        var cmp = env.BuildsVm.Comparison;
        cmp.IsOpen.Should().BeTrue();
        cmp.Rows.Select(r => (r.Row.Id, r.Row.Change)).Should().BeEquivalentTo(new[]
        {
            (402L, LuaCompareChange.Added),
            (401L, LuaCompareChange.Removed),
        });
        cmp.CloseCommand.Execute(null);

        env.BuildsVm.ReadVaultLua = _ => null;
        await env.BuildsVm.CompareVaultCommand.ExecuteAsync(null);
        cmp.IsOpen.Should().BeFalse();
        env.Toast.Shown.Should().Contain(t => t.Error && t.Message == Resources.Strings.Compare_NoVaultCopy);

        env.BuildsVm.ReadVaultLua = _ => "addappid(400)\naddappid(401)";
        await env.BuildsVm.CompareVaultCommand.ExecuteAsync(null);
        cmp.IsOpen.Should().BeTrue();
        cmp.IsIdentical.Should().BeTrue();
        File.ReadAllText(Path.Combine(env.PlugDir, "400.lua")).Should().Be("addappid(400)\naddappid(401)", "comparing never writes");

        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var view = new Views.BuildsView(env.BuildsVm);
                window = Ui111.Offscreen(view, 760, 560);
                window.Show();
                Ui111.Pump(window);
                view.CompareOverlay.Visibility.Should().Be(Visibility.Visible);

                PressEscape(view);
                cmp.IsOpen.Should().BeFalse("Esc closes the comparator first");
                env.BuildsVm.IsShowingDetail.Should().BeTrue("and leaves the detail open");
                PressEscape(view);
                env.BuildsVm.IsShowingDetail.Should().BeFalse("the next Esc leaves the detail");
            });
        }
        finally
        {
            host.On(_ => window?.Close());
        }

        static void PressEscape(UIElement source) =>
            source.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(source), 0, System.Windows.Input.Key.Escape)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            });
    }

    [Fact]
    public async Task Depots_compare_closes_on_BackToGrid_and_ignores_stale_vault_read()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)");
        var preset = env.Vault.SaveText(400, "addappid(400)\n-- other", "Older")!;
        await env.BuildsVm.LoadAsync();
        await env.BuildsVm.SelectAppAsync(400);
        env.BuildsVm.SelectedVariant = env.BuildsVm.Variants.Single(v => v.Hash == preset.Hash);

        env.BuildsVm.CompareSelectedCommand.Execute(null);
        env.BuildsVm.Comparison.IsOpen.Should().BeTrue();
        env.BuildsVm.BackToGridCommand.Execute(null);
        env.BuildsVm.Comparison.IsOpen.Should().BeFalse("leaving the game closes an open comparator");

        await env.BuildsVm.SelectAppAsync(400);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        env.BuildsVm.ReadVaultLua = _ =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return "addappid(400)";
        };

        var compareTask = env.BuildsVm.CompareVaultCommand.ExecuteAsync(null);
        started.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
        env.BuildsVm.BackToGridCommand.Execute(null);
        release.Set();
        await compareTask;

        env.BuildsVm.Comparison.IsOpen.Should().BeFalse("a slow vault read must not reopen the comparator after leaving the game");
    }

    [Fact]
    public async Task Depots_delete_preset_asks_the_dark_confirm_and_fails_closed_without_it()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)");
        var preset = env.Vault.SaveText(400, "addappid(400)\n-- older preset", "Older")!;
        await env.BuildsVm.LoadAsync();
        await env.BuildsVm.SelectAppAsync(400);
        env.BuildsVm.SelectedVariant = env.BuildsVm.Variants.Single(v => v.Hash == preset.Hash);
        bool Stored() => env.Vault.GetVariants(400).Any(v => v.Hash == preset.Hash);

        env.BuildsVm.Confirm = null; // App never wired it: nothing is deleted
        env.BuildsVm.DeleteVariantCommand.Execute(null);
        Stored().Should().BeTrue();

        ConfirmRequest? asked = null;
        env.BuildsVm.Confirm = r => { asked = r; return false; };
        env.BuildsVm.DeleteVariantCommand.Execute(null);
        Stored().Should().BeTrue("Cancel deletes nothing");
        asked.Should().NotBeNull();
        asked!.Title.Should().Be(Resources.Strings.Builds_Delete_Title);
        asked.ConfirmText.Should().Be(Resources.Strings.Builds_Action_Delete);
        asked.IsDanger.Should().BeTrue();
        asked.Body.Should().Contain(preset.DisplayLabel);

        env.BuildsVm.Confirm = _ => true;
        env.BuildsVm.DeleteVariantCommand.Execute(null);
        Stored().Should().BeFalse();
    }

    [Fact]
    public async Task Manage_bulk_removal_and_the_restart_offer_go_through_the_dark_confirm()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)");
        env.WriteLua(620, "addappid(620)");
        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        foreach (var t in env.ManageVm.Items) t.IsSelected = true;

        env.ManageVm.Confirm = null;
        await env.ManageVm.DeleteSelectedCommand.ExecuteAsync(null);
        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue("no confirm wired = declined");

        var asked = new List<ConfirmRequest>();
        env.ManageVm.Confirm = r => { asked.Add(r); return r.IsDanger; }; // remove: yes; restart Steam: not now
        await env.ManageVm.DeleteSelectedCommand.ExecuteAsync(null);

        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeFalse();
        File.Exists(Path.Combine(env.PlugDir, "620.lua")).Should().BeFalse();
        asked.Should().HaveCount(2);
        asked[0].Title.Should().Be(Resources.Strings.Manage_DeleteMany_Title);
        asked[0].IsDanger.Should().BeTrue();
        asked[1].Should().Be(BuildsViewModel.RestartSteamRequest);
        asked[1].IsDanger.Should().BeFalse("restarting Steam is not destructive: Primary, still Cancel by default");
    }

    [Fact]
    public void The_dark_confirm_dialog_renders_any_request_with_Cancel_as_the_safe_default()
    {
        host.On(_ =>
        {
            var danger = new Views.RemoveGameDialog(new ConfirmRequest("Delete?", "body", "Delete", Heading: "Portal"));
            danger.Title.Should().Be("Delete?");
            danger.GameNameText.Text.Should().Be("Portal");
            danger.AppIdText.Visibility.Should().Be(Visibility.Collapsed);
            danger.VaultNotice.Visibility.Should().Be(Visibility.Collapsed);
            danger.RemoveButton.Content.Should().Be("Delete");
            danger.RemoveButton.Appearance.Should().Be(Wpf.Ui.Controls.ControlAppearance.Danger);
            danger.RemoveButton.IsDefault.Should().BeFalse();
            danger.CancelButton.IsCancel.Should().BeTrue();

            var restart = new Views.RemoveGameDialog(BuildsViewModel.RestartSteamRequest);
            restart.RemoveButton.Appearance.Should().Be(Wpf.Ui.Controls.ControlAppearance.Primary);
            restart.GameNameText.Visibility.Should().Be(Visibility.Collapsed);

            var removeGame = new Views.RemoveGameDialog("Portal", 400);
            removeGame.VaultNotice.Visibility.Should().Be(Visibility.Visible);
            removeGame.AppIdText.Visibility.Should().Be(Visibility.Visible);
            removeGame.RemoveButton.Appearance.Should().Be(Wpf.Ui.Controls.ControlAppearance.Danger);
        });
    }

    [Fact]
    public async Task The_wired_cleanup_service_refuses_while_any_install_holds_the_install_lock()
    {
        var env = new Env(_root, host);
        env.WriteLua(400, "addappid(400)");
        var installer = new LuaInstaller(env.Steam, env.Settings, env.Cache, env.Vault);
        var appList = new SteamAppListCache(Path.Combine(_root, "applist2.json"), new StubOfflineHandler());
        var backups = new Services.Backups.ManifestBackupService(env.Settings, env.Steam, installer, appList, env.Toast);
        var queue = host.On(_ => new DownloadQueue(env.Cache));
        var cleanup = new GameCleanupService(env.Steam, env.Library, env.Vault, env.Cache, env.Settings, queue, backups, installer);

        var installLock = (Lock)typeof(LuaInstaller)
            .GetField("_installLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(installer)!;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = Task.Run(() => { lock (installLock) { entered.Set(); release.Wait(); } }); // an install mid-flight
        entered.Wait();
        try
        {
            installer.IsInstalling.Should().BeTrue();
            (await cleanup.CleanAsync(400, GameCleanupScope.LuaOnly)).BlockReason
                .Should().Be(GameCleanupBlockReason.OperationInProgress);
            File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue();
        }
        finally
        {
            release.Set();
            await holder;
        }

        installer.IsInstalling.Should().BeFalse();
        (await cleanup.CleanAsync(400, GameCleanupScope.LuaOnly)).LuaDeleted.Should().BeTrue();
    }

    [Fact]
    public void The_download_queue_reports_an_active_item_per_appid()
    {
        var cache = new CacheService(Path.Combine(_root, "q-cache"));
        var queue = host.On(_ => new DownloadQueue(cache));
        var job = new DownloadJob(
            DownloadKind.Manifest, "manifest:400", 400, "Portal", "", null,
            (_, _, _) => throw new InvalidOperationException("never run"),
            (_, _, _) => throw new InvalidOperationException("never run"));

        queue.HasActiveFor(400).Should().BeFalse();
        var item = host.On(_ => { var i = new DownloadItem(job); queue.Items.Add(i); return i; });
        queue.HasActiveFor(400).Should().BeTrue();
        queue.HasActiveFor(620).Should().BeFalse();

        host.On(_ => item.Status = DownloadStatus.Completed);
        queue.HasActiveFor(400).Should().BeFalse("a finished download no longer blocks cleanup");
    }

    // ── Depots "Remove game" shares the cleanup busy guard; Manage bulk toast names the cause ──

    [Theory]
    [InlineData(false)] // a download / install / manifest backup is running for the game
    [InlineData(true)]  // the probe itself failed (dispatcher shutting down): counts as busy
    public async Task Depots_remove_game_is_refused_fail_closed_while_the_game_is_busy(bool probeThrows)
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        string loose = Path.Combine(env.PlugDir, "400_777.lua");
        File.WriteAllText(loose, "addappid(400)\n-- build 777");
        env.Vault.SaveText(400, "addappid(400)\n-- saved", "Saved");
        string backupZip = Path.Combine(env.BackupDir, "400", "400.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(backupZip)!);
        File.WriteAllBytes(backupZip, [1, 2, 3, 4]);
        string vaultAppDir = Path.Combine(env.Dir, "vault", "400");

        await env.BuildsVm.LoadAsync();
        var tile = env.BuildsVm.Items.Single(g => g.AppId == 400);
        long? probed = null;
        env.IsBusy = id => { probed = id; return probeThrows ? throw new InvalidOperationException("dispatcher gone") : true; };
        env.BuildsVm.ConfirmRemoveGame = (_, _) => true;

        env.BuildsVm.RemoveGameCommand.Execute(tile);

        probed.Should().Be(400);
        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue("a busy game keeps its live lua");
        File.Exists(loose).Should().BeTrue();
        Directory.Exists(vaultAppDir).Should().BeTrue("the LuaVault folder is not touched either");
        File.ReadAllBytes(backupZip).Should().Equal([1, 2, 3, 4]);
        env.BuildsVm.Items.Should().Contain(g => g.AppId == 400);
        env.Toast.Shown.Should().ContainSingle(t => t.Error).Which.Should().Be((
            Resources.Strings.Builds_Title,
            GameCleanupMessages.DescribeBlock(tile.Name, GameCleanupBlockReason.OperationInProgress),
            true));

        env.IsBusy = static _ => false; // once it finishes, the same click removes the game
        env.BuildsVm.RemoveGameCommand.Execute(tile);
        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeFalse();
        Directory.Exists(vaultAppDir).Should().BeFalse();
        File.ReadAllBytes(backupZip).Should().Equal([1, 2, 3, 4]);
    }

    [Fact]
    public void The_wired_busy_probe_sees_an_active_download_for_that_game_only()
    {
        using var env = NewEnv();
        var installer = new LuaInstaller(env.Steam, env.Settings, env.Cache, env.Vault);
        var appList = new SteamAppListCache(Path.Combine(_root, "applist3.json"), new StubOfflineHandler());
        var backups = new Services.Backups.ManifestBackupService(env.Settings, env.Steam, installer, appList, env.Toast);
        var queue = host.On(_ => new DownloadQueue(env.Cache));
        var cleanup = new GameCleanupService(env.Steam, env.Library, env.Vault, env.Cache, env.Settings, queue, backups, installer);
        var job = new DownloadJob(
            DownloadKind.Manifest, "manifest:400", 400, "Portal", "", null,
            (_, _, _) => throw new InvalidOperationException("never run"),
            (_, _, _) => throw new InvalidOperationException("never run"));

        cleanup.IsAppBusy(400).Should().BeFalse();
        host.On(_ => { queue.Items.Add(new DownloadItem(job)); return 0; });
        cleanup.IsAppBusy(400).Should().BeTrue();
        cleanup.IsAppBusy(620).Should().BeFalse();
    }

    [Fact]
    public async Task Manage_bulk_removal_toast_says_why_each_game_was_not_removed()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteLua(620, "addappid(620)");
        env.WriteLua(730, "addappid(730)");
        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        foreach (var t in env.ManageVm.Items) t.IsSelected = true;
        string busyName = env.ManageVm.Items.Single(t => t.AppId == 400).Name;
        string lockedName = env.ManageVm.Items.Single(t => t.AppId == 620).Name;

        env.IsBusy = static id => id == 400;
        env.ManageVm.Confirm = r => r != BuildsViewModel.RestartSteamRequest; // remove: yes; restart Steam: never
        using (new FileStream(Path.Combine(env.PlugDir, "620.lua"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await env.ManageVm.DeleteSelectedCommand.ExecuteAsync(null);

        File.Exists(Path.Combine(env.PlugDir, "400.lua")).Should().BeTrue();
        File.Exists(Path.Combine(env.PlugDir, "620.lua")).Should().BeTrue();
        File.Exists(Path.Combine(env.PlugDir, "730.lua")).Should().BeFalse();

        var toast = env.Toast.Shown.Should().ContainSingle(t => t.Error).Which;
        toast.Title.Should().Be(Resources.Strings.Manage_RemoveFailed_Title);
        toast.Message.Should()
            .StartWith(string.Format(Resources.Strings.Manage_RemoveFailed_Count, 2) + "\n", "two distinct causes, one per line")
            .And.Contain(GameCleanupMessages.DescribeBlock(busyName, GameCleanupBlockReason.OperationInProgress))
            .And.Contain(lockedName + ": ", "the real delete error is shown, not just a count");
    }

    private static GameCleanupResult Blocked(GameCleanupBlockReason reason) =>
        new(GameCleanupScope.LuaOnly, false, 0, 0, false, false, 0, reason, []);

    private static GameCleanupResult Errored(string error) =>
        new(GameCleanupScope.LuaOnly, false, 0, 0, false, false, 0, GameCleanupBlockReason.None, [error]);

    [Fact]
    public void Bulk_failure_body_names_one_shared_cause_once_and_lists_distinct_ones()
    {
        string Head(int n) => string.Format(Resources.Strings.Manage_RemoveFailed_Count, n);
        string Busy(string names) => GameCleanupMessages.DescribeBlock(names, GameCleanupBlockReason.OperationInProgress);
        var busy = Blocked(GameCleanupBlockReason.OperationInProgress);

        ManageViewModel.BuildDeleteManyFailureBody([("Portal", busy), ("Portal 2", busy)])
            .Should().Be($"{Head(2)} {Busy("Portal, Portal 2")}");

        ManageViewModel.BuildDeleteManyFailureBody([("A", busy), ("B", busy), ("C", busy), ("D", busy)])
            .Should().Be($"{Head(4)} {Busy("A, B, C, …")}", "a long run of names is cut, not the cause");

        ManageViewModel.BuildDeleteManyFailureBody(
            [("A", busy), ("B", Blocked(GameCleanupBlockReason.UnreadableSiblingLua)), ("C", Errored("in use")), ("D", busy)])
            .Should().Be($"{Head(4)}\n{Busy("A, D")}\nB: {Resources.Strings.Cleanup_Err_UnreadableSibling}\nC: in use",
                "a reason that doesn't name its game gets the name as a prefix");

        ManageViewModel.BuildDeleteManyFailureBody(
            [("A", busy), ("B", Blocked(GameCleanupBlockReason.SteamNotFound)), ("C", Errored("x")), ("D", Errored("y"))])
            .Should().EndWith("\nC: x\n(+1)", "at most three causes, then how many more");
    }

    [Fact]
    public void The_restart_steam_offer_has_one_seam_the_dark_confirm()
    {
        const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        typeof(BuildsViewModel).GetProperty("OfferRestartSteamOverride", All).Should().BeNull();
        typeof(ManageViewModel).GetProperty("OfferRestartSteamOverride", All).Should().BeNull();
    }

    // ── Front 3: Sort, Quick Clear Search (×) & Filter Count in Manage & Depots ──

    [Fact]
    public async Task Manage_and_Depots_support_deterministic_sort_clear_search_and_filter_counter_in_both_view_modes()
    {
        using var env = NewEnv();
        env.WriteLua(620, "addappid(620)");
        env.WriteLua(400, "addappid(400)");
        env.WriteLua(730, "addappid(730)");
        foreach (var (id, ts) in new (long Id, DateTime Ts)[]
        {
            (400, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            (620, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            (730, new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc)),
        })
        {
            string p = Path.Combine(env.PlugDir, $"{id}.lua");
            File.SetCreationTimeUtc(p, ts);
            File.SetLastWriteTimeUtc(p, ts);
        }

        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;

        env.ManageVm.TotalCount.Should().Be(3);
        env.ManageVm.ShowFilterCount.Should().BeFalse();
        env.ManageVm.HasSearchText.Should().BeFalse();

        env.ManageVm.SelectedSort = ManageViewModel.AppIdOption;
        env.ManageVm.GridItems!.Select(t => t.AppId).Should().Equal(400, 620, 730);
        env.ManageVm.ViewMode = LibraryViewMode.List;
        env.ManageVm.ListItems!.Select(t => t.AppId).Should().Equal(400, 620, 730);

        env.ManageVm.SelectedSort = ManageViewModel.RecentlyAddedOption;
        env.ManageVm.ListItems!.Select(t => t.AppId).Should().Equal(620, 730, 400);

        env.ManageVm.SearchText = "620";
        env.ManageVm.HasSearchText.Should().BeTrue();
        env.ManageVm.ShowFilterCount.Should().BeTrue();
        env.ManageVm.FilterCountText.Should().Be("1 / 3");

        env.ManageVm.ClearSearchCommand.Execute(null);
        env.ManageVm.SearchText.Should().BeEmpty();
        env.ManageVm.HasSearchText.Should().BeFalse();
        env.ManageVm.ShowFilterCount.Should().BeFalse();
        env.ManageVm.ListItems!.Should().HaveCount(3);

        // Depots (BuildsViewModel)
        await env.BuildsVm.LoadAsync();
        env.BuildsVm.TotalCount.Should().Be(3);
        env.BuildsVm.ShowFilterCount.Should().BeFalse();
        env.BuildsVm.HasSearchText.Should().BeFalse();

        env.BuildsVm.SelectedSort = BuildsViewModel.AppIdOption;
        env.BuildsVm.GridItems!.Select(g => g.AppId).Should().Equal(400, 620, 730);

        env.BuildsVm.SelectedSort = BuildsViewModel.RecentlyAddedOption;
        env.BuildsVm.ViewMode = LibraryViewMode.List;
        env.BuildsVm.ListItems!.Select(g => g.AppId).Should().Equal(620, 730, 400);

        // Pure tie-breaker check for BuildsViewModel.SortGames
        var sameA = new LuaTileViewModel(500, "500.lua", new DateTime(2025, 1, 1), "Same", false);
        var sameB = new LuaTileViewModel(100, "100.lua", new DateTime(2025, 1, 1), "Same", false);
        var alpha = new LuaTileViewModel(200, "200.lua", new DateTime(2026, 1, 1), "Alpha", false);
        BuildsViewModel.SortGames([sameA, sameB, alpha], BuildsViewModel.NameAscOption)
            .Select(g => g.AppId).Should().Equal(200, 100, 500);
        BuildsViewModel.SortGames([sameA, sameB, alpha], BuildsViewModel.NameDescOption)
            .Select(g => g.AppId).Should().Equal(100, 500, 200);

        env.BuildsVm.SearchText = "730";
        env.BuildsVm.HasSearchText.Should().BeTrue();
        env.BuildsVm.ShowFilterCount.Should().BeTrue();
        env.BuildsVm.FilterCountText.Should().Be("1 / 3");

        env.BuildsVm.ClearSearchCommand.Execute(null);
        env.BuildsVm.SearchText.Should().BeEmpty();
        env.BuildsVm.HasSearchText.Should().BeFalse();
        env.BuildsVm.ShowFilterCount.Should().BeFalse();
        env.BuildsVm.ListItems!.Should().HaveCount(3);
    }

    [Fact]
    public async Task ManageView_and_BuildsView_toolbar_sort_clear_and_counter_bind_and_update_live()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteLua(620, "addappid(620)");
        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        await env.BuildsVm.LoadAsync();

        Window? window = null;
        var originalMotion = Themes.Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Themes.Motion.AnimationsEnabledProvider = static () => false;

                var manageView = new Views.ManageView(env.ManageVm);
                window = new Window
                {
                    Width = 960,
                    Height = 700,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Content = manageView,
                };
                window.Show();
                window.UpdateLayout();

                manageView.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
                manageView.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);
                manageView.SortPicker.Items.Count.Should().Be(env.ManageVm.SortOptions.Count);
                System.Windows.Automation.AutomationProperties.GetName(manageView.ClearSearchButton)
                    .Should().Be(Resources.Strings.Common_ClearSearch);

                env.ManageVm.SearchText = "400";
                window.UpdateLayout();
                manageView.ClearSearchButton.Visibility.Should().Be(Visibility.Visible);
                manageView.FilterCountBadge.Visibility.Should().Be(Visibility.Visible);
                env.ManageVm.FilterCountText.Should().Be("1 / 2");

                manageView.ClearSearchButton.Command!.Execute(null);
                window.UpdateLayout();
                env.ManageVm.SearchText.Should().BeEmpty();
                manageView.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
                manageView.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);

                var buildsView = new Views.BuildsView(env.BuildsVm);
                window.Content = buildsView;
                window.UpdateLayout();

                buildsView.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
                buildsView.FilterCountBadge.Visibility.Should().Be(Visibility.Collapsed);
                buildsView.SortPicker.Items.Count.Should().Be(env.BuildsVm.SortOptions.Count);

                env.BuildsVm.QuickFilter = BuildsQuickFilter.All;
                env.BuildsVm.SearchText = "620";
                window.UpdateLayout();
                buildsView.ClearSearchButton.Visibility.Should().Be(Visibility.Visible);
                buildsView.FilterCountBadge.Visibility.Should().Be(Visibility.Visible);
                env.BuildsVm.FilterCountText.Should().Be("1 / 2");

                buildsView.ClearSearchButton.Command!.Execute(null);
                window.UpdateLayout();
                env.BuildsVm.SearchText.Should().BeEmpty();
                buildsView.ClearSearchButton.Visibility.Should().Be(Visibility.Collapsed);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Themes.Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public async Task Manage_and_Depots_quick_actions_copy_appid_handle_clipboard_errors_and_open_validated_game_folder()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteLua(620, "addappid(620)");
        env.WriteAcf(400, "Portal", 2048, 401);
        string expectedPortalDir = Path.GetFullPath(Path.Combine(env.CommonDir, "Portal"));

        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        await env.BuildsVm.LoadAsync();

        var manageInstalled = env.ManageVm.Items.Single(t => t.AppId == 400);
        var manageMissing = env.ManageVm.Items.Single(t => t.AppId == 620);

        string? copied = null;
        string? openedFolder = null;
        env.ManageVm.SetClipboardText = text => copied = text;
        env.ManageVm.OpenFolderAction = path => openedFolder = path;

        // Context menu on a game that is not open: the Steam library lookup (libraryfolders.vdf + ACF reads)
        // runs off the UI thread, so the command is async and still opens the validated folder.
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)env.ManageVm.OpenGameFolderCommand).ExecuteAsync(manageInstalled);
        openedFolder.Should().Be(expectedPortalDir);
        ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)env.BuildsVm.OpenGameFolderCommand).Should().NotBeNull();
        openedFolder = null;

        await env.ManageVm.OpenDetailCommand.ExecuteAsync(manageInstalled);
        env.ManageVm.CanOpenSelectedGameFolder.Should().BeTrue();
        env.ManageVm.SelectedGameInstallDir.Should().Be(expectedPortalDir);

        env.ManageVm.CopyAppIdCommand.Execute(manageInstalled);
        copied.Should().Be("400");
        env.ManageVm.QuickActionFailed.Should().BeFalse();
        env.ManageVm.QuickActionFeedback.Should().Be(string.Format(Resources.Strings.Common_AppIdCopied, "400"));

        env.ManageVm.OpenGameFolderCommand.Execute(manageInstalled);
        openedFolder.Should().Be(expectedPortalDir);

        // Clipboard busy (COMException) never crashes and shows polite inline error feedback.
        env.ManageVm.SetClipboardText = _ => throw new COMException("Clipboard busy", unchecked((int)0x800401D0));
        env.ManageVm.CopyAppIdCommand.Execute(manageInstalled);
        env.ManageVm.QuickActionFailed.Should().BeTrue();
        env.ManageVm.QuickActionFeedback.Should().Be(Resources.Strings.Downloads_Err_ClipboardBusy);

        // Missing install dir disables button and shows safe error when invoked directly.
        await env.ManageVm.OpenDetailCommand.ExecuteAsync(manageMissing);
        env.ManageVm.CanOpenSelectedGameFolder.Should().BeFalse();
        openedFolder = null;
        env.ManageVm.OpenGameFolderCommand.Execute(manageMissing);
        openedFolder.Should().BeNull();
        env.ManageVm.QuickActionFailed.Should().BeTrue();
        env.ManageVm.QuickActionFeedback.Should().Be(Resources.Strings.Game_FolderNotFound);

        // Live UI check on ManageDetailFlyout and BuildsDetailPane.
        Window? window = null;
        var originalMotion = Themes.Motion.AnimationsEnabledProvider;
        try
        {
            await env.ManageVm.OpenDetailCommand.ExecuteAsync(manageInstalled);
            env.ManageVm.SetClipboardText = text => copied = text;

            host.On(_ =>
            {
                Themes.Motion.AnimationsEnabledProvider = static () => false;

                var flyout = new Views.ManageDetailFlyout { DataContext = env.ManageVm };
                window = new Window
                {
                    Width = 960,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Content = flyout,
                };
                window.Show();
                window.UpdateLayout();

                System.Windows.Automation.AutomationProperties.GetName(flyout.CopyAppIdButton)
                    .Should().Be(Resources.Strings.Manage_Action_CopyAppId);
                System.Windows.Automation.AutomationProperties.GetName(flyout.OpenGameFolderButton)
                    .Should().Be(Resources.Strings.Manage_Action_OpenGameFolder);
                System.Windows.Automation.AutomationProperties.GetLiveSetting(flyout.QuickActionFeedbackText)
                    .Should().Be(System.Windows.Automation.AutomationLiveSetting.Polite);

                flyout.OpenGameFolderButton.IsEnabled.Should().BeTrue();
                flyout.CopyAppIdButton.Command!.Execute(manageInstalled);
                window.UpdateLayout();
                flyout.QuickActionFeedbackText.Visibility.Should().Be(Visibility.Visible);
                flyout.QuickActionFeedbackText.Text.Should().Be(string.Format(Resources.Strings.Common_AppIdCopied, "400"));

                // Depots detail pane quick actions
                var buildsPane = new Views.BuildsDetailPane { DataContext = env.BuildsVm };
                window.Content = buildsPane;
                window.UpdateLayout();

                System.Windows.Automation.AutomationProperties.GetName(buildsPane.CopyAppIdButton)
                    .Should().Be(Resources.Strings.Manage_Action_CopyAppId);
                System.Windows.Automation.AutomationProperties.GetName(buildsPane.OpenGameFolderButton)
                    .Should().Be(Resources.Strings.Manage_Action_OpenGameFolder);
                System.Windows.Automation.AutomationProperties.GetLiveSetting(buildsPane.QuickActionFeedbackText)
                    .Should().Be(System.Windows.Automation.AutomationLiveSetting.Polite);
            });

            string? buildsCopied = null;
            string? buildsOpened = null;
            env.BuildsVm.SetClipboardText = text => buildsCopied = text;
            env.BuildsVm.OpenFolderAction = path => buildsOpened = path;

            var buildsInstalled = env.BuildsVm.Items.Single(t => t.AppId == 400);
            var buildsMissing = env.BuildsVm.Items.Single(t => t.AppId == 620);

            host.On(_ => env.BuildsVm.OpenGameCommand.Execute(buildsInstalled));
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (!env.BuildsVm.CanOpenActiveGameFolder && DateTime.UtcNow < deadline)
                await Task.Delay(15);

            host.On(_ =>
            {
                env.BuildsVm.CanOpenActiveGameFolder.Should().BeTrue();
                var buildsPane = (Views.BuildsDetailPane)window!.Content;
                window.UpdateLayout();
                buildsPane.OpenGameFolderButton.IsEnabled.Should().BeTrue();

                buildsPane.CopyAppIdButton.Command!.Execute(buildsInstalled);
                buildsCopied.Should().Be("400");
                buildsPane.QuickActionFeedbackText.Visibility.Should().Be(Visibility.Visible);

                buildsPane.OpenGameFolderButton.Command!.Execute(buildsInstalled);
                buildsOpened.Should().Be(expectedPortalDir);

                // Clipboard exception handled cleanly in Depots too
                env.BuildsVm.SetClipboardText = _ => throw new COMException("Locked", unchecked((int)0x800401D0));
                buildsPane.CopyAppIdButton.Command!.Execute(buildsInstalled);
                env.BuildsVm.QuickActionFailed.Should().BeTrue();
                env.BuildsVm.QuickActionFeedback.Should().Be(Resources.Strings.Downloads_Err_ClipboardBusy);

                // Not-installed game disables OpenGameFolderButton and refuses open safely
                env.BuildsVm.OpenGameCommand.Execute(buildsMissing);
                window.UpdateLayout();
                buildsPane.OpenGameFolderButton.IsEnabled.Should().BeFalse();
                buildsOpened = null;
                env.BuildsVm.OpenGameFolderCommand.Execute(buildsMissing);
                buildsOpened.Should().BeNull();
                env.BuildsVm.QuickActionFailed.Should().BeTrue();
                env.BuildsVm.QuickActionFeedback.Should().Be(Resources.Strings.Game_FolderNotFound);
            });

            // Deleting the directory on disk after resolution must still fail-closed on re-validation.
            Directory.Delete(expectedPortalDir, recursive: true);
            host.On(_ =>
            {
                openedFolder = null;
                env.ManageVm.OpenGameFolderCommand.Execute(manageInstalled);
                openedFolder.Should().BeNull();
                env.ManageVm.SelectedGameInstallDir.Should().BeNull();
                env.ManageVm.QuickActionFailed.Should().BeTrue();
                env.ManageVm.QuickActionFeedback.Should().Be(Resources.Strings.Game_FolderNotFound);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Themes.Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    /// <summary>
    /// 1.9.5: ManageDetailFlyout groups actions into Play, a 4-icon shortcut bar (no duplicate Copy App ID button),
    /// 3 direct actions, a collapsed-by-default "Saves, backup &amp; tools" Expander, and Remove game at the footer.
    /// Every icon shortcut must expose localized ToolTip + AutomationProperties.Name, and no visible label may clip
    /// across all 30 shipped languages.
    /// </summary>
    [Fact]
    public async Task Manage_detail_action_labels_are_never_clipped_in_any_language()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteAcf(400, "Portal", 2048, 401);
        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        await env.ManageVm.OpenDetailCommand.ExecuteAsync(env.ManageVm.Items.Single(t => t.AppId == 400));

        string[] cultures = ["en", "ar", "bg", "cs", "da", "de", "el", "es", "es-419", "fi", "fr", "hu", "id", "it", "ja",
            "ko", "nb", "nl", "pl", "pt-BR", "pt-PT", "ro", "ru", "sv", "th", "tr", "uk", "vi", "zh-Hans", "zh-Hant"];
        host.On(_ =>
        {
            var originalCulture = CultureInfo.CurrentUICulture;
            var originalMotion = Themes.Motion.AnimationsEnabledProvider;
            Themes.Motion.AnimationsEnabledProvider = static () => false;
            var clipped = new List<string>();
            int checkedButtons = 0;
            try
            {
                foreach (string culture in cultures)
                {
                    // x:Static labels resolve when the view loads, on this thread: a fresh flyout per language.
                    CultureInfo.CurrentUICulture = new CultureInfo(culture);
                    var flyout = new Views.ManageDetailFlyout { DataContext = env.ManageVm };
                    var window = new Window
                    {
                        Width = 960,
                        Height = 720,
                        Left = -20000,
                        Top = -20000,
                        ShowActivated = false,
                        ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Content = flyout,
                    };
                    try
                    {
                        window.Show();
                        window.UpdateLayout();

                        flyout.ToolsExpander.IsExpanded.Should().BeFalse(
                            $"tools expander starts collapsed in {culture}");

                        // Only one Copy App ID button exists (in the header; redundant full-width copy removed).
                        Descendants<System.Windows.Controls.Primitives.ButtonBase>(flyout)
                            .Count(b => ReferenceEquals(b.Command, env.ManageVm.CopyAppIdCommand))
                            .Should().Be(1, $"Copy App ID should live solely in the header in {culture}");

                        // Compact 4-icon shortcut strip carries localized ToolTip + accessible Name without label text.
                        (Wpf.Ui.Controls.Button Btn, string Key)[] shortcuts =
                        [
                            (flyout.OpenGameFolderButton, Resources.Strings.Manage_Action_OpenGameFolder),
                            (flyout.RevealFileButton, Resources.Strings.Manage_Action_Reveal),
                            (flyout.OpenInSteamButton, Resources.Strings.Manage_Action_OpenInSteam),
                            (flyout.OpenStoreButton, Resources.Strings.Manage_Action_OpenStore),
                        ];
                        foreach (var (btn, localized) in shortcuts)
                        {
                            btn.IsVisible.Should().BeTrue($"{culture}: shortcut should be visible");
                            btn.Content.Should().BeNull($"{culture}: shortcut is icon-only");
                            btn.ToolTip.Should().Be(localized);
                            System.Windows.Automation.AutomationProperties.GetName(btn).Should().Be(localized);
                        }
                        if (culture == "pt-BR")
                            flyout.OpenStoreButton.ToolTip.Should().Be("Abrir página da loja");

                        // Expand the tools section so its header and all 4 nested action labels are laid out too.
                        flyout.ToolsExpander.IsExpanded = true;
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                            static () => { }, System.Windows.Threading.DispatcherPriority.Background);
                        window.UpdateLayout();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                            static () => { }, System.Windows.Threading.DispatcherPriority.Background);
                        window.UpdateLayout();

                        if (Descendants<TextBlock>(flyout.ToolsExpander)
                            .FirstOrDefault(t => t.Text == Resources.Strings.Manage_ToolsSection_Header) is { } hdrTb
                            && IsClippedWithin(hdrTb, flyout.ToolsExpander))
                        {
                            clipped.Add($"{culture}: ExpanderHeader({hdrTb.Text})");
                        }

                        var expanderButtons = Descendants<Wpf.Ui.Controls.Button>(flyout.ToolsExpander)
                            .Where(b => b.IsVisible)
                            .ToList();
                        expanderButtons.Should().HaveCount(4,
                            $"all 4 backup/save/tool actions should sit inside ToolsExpander in {culture}");

                        foreach (var button in Descendants<Wpf.Ui.Controls.Button>(flyout))
                        {
                            if (button.Content is not string label || !button.IsVisible) continue;
                            var text = Descendants<TextBlock>(button).FirstOrDefault(t => t.Text == label);
                            if (text is null) continue;
                            checkedButtons++;
                            if (IsClippedWithin(text, button)) clipped.Add($"{culture}: {label}");
                        }
                    }
                    finally { window.Close(); }
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = originalCulture;
                Themes.Motion.AnimationsEnabledProvider = originalMotion;
            }
            checkedButtons.Should().BeGreaterThanOrEqualTo(cultures.Length * 9,
                "every language renders Play, 3 direct actions, 4 expanded tool actions, and Remove game");
            clipped.Should().BeEmpty("a detail action or expander header must never cut its own label");
        });
    }

    [Fact]
    public async Task Manage_detail_flyout_loads_via_CompiledBaml_with_4_icon_bar_and_collapsed_expander()
    {
        using var env = NewEnv();
        env.WriteLua(400, "addappid(400)");
        env.WriteAcf(400, "Portal", 2048, 401);
        await env.ManageVm.LoadAsync();
        env.ManageVm.CancelBackgroundPrefetch();
        await env.ManageVm.PrefetchTask;
        await env.ManageVm.OpenDetailCommand.ExecuteAsync(env.ManageVm.Items.Single(t => t.AppId == 400));

        host.On(_ =>
        {
            var originalMotion = Themes.Motion.AnimationsEnabledProvider;
            Themes.Motion.AnimationsEnabledProvider = static () => false;
            var flyout = CompiledBaml.LoadView("Views/ManageDetailFlyout.xaml");
            flyout.DataContext = env.ManageVm;
            var window = new Window
            {
                Width = 960,
                Height = 720,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Content = flyout,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                var shortcutBar = Descendants<Grid>(flyout).Single(g => g.Name == "ShortcutActionsBar");
                var shortcutButtons = Descendants<Wpf.Ui.Controls.Button>(shortcutBar).ToList();
                shortcutButtons.Should().HaveCount(4);
                shortcutButtons.Should().OnlyContain(b => b.IsVisible && b.Content == null && b.ActualWidth > 0);

                Descendants<Wpf.Ui.Controls.Button>(flyout)
                    .Should().NotContain(b => ReferenceEquals(b.Command, env.ManageVm.CopyAppIdCommand),
                        "redundant full-width Copy App ID action was removed");
                Descendants<System.Windows.Controls.Button>(flyout)
                    .Should().ContainSingle(b => b.Name == "CopyAppIdButton"
                        && ReferenceEquals(b.Command, env.ManageVm.CopyAppIdCommand));

                var expander = Descendants<Expander>(flyout).Single(e => e.Name == "ToolsExpander");
                expander.IsExpanded.Should().BeFalse();
                expander.IsExpanded = true;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    static () => { }, System.Windows.Threading.DispatcherPriority.Background);
                window.UpdateLayout();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    static () => { }, System.Windows.Threading.DispatcherPriority.Background);
                window.UpdateLayout();

                var nested = Descendants<Wpf.Ui.Controls.Button>(expander).Where(b => b.IsVisible).ToList();
                nested.Should().HaveCount(4);
                nested.Select(b => b.Command).Should().Contain(
                [
                    env.ManageVm.SaveBackupCommand,
                    env.ManageVm.ImportSaveCommand,
                    env.ManageVm.GenerateLocalPackageCommand,
                    env.ManageVm.RemoveDrmCommand,
                ]);
            }
            finally
            {
                window.Close();
                Themes.Motion.AnimationsEnabledProvider = originalMotion;
            }
        });
    }

    /// <summary>
    /// Whether layout cut <paramref name="text"/> anywhere up to <paramref name="container"/>. An element arranged
    /// narrower than it asked for keeps its full ActualWidth and gets a layout clip instead, so the clip is the
    /// evidence (a ClipToBounds clip as wide as the element itself is not a cut).
    /// </summary>
    private static bool IsClippedWithin(FrameworkElement text, FrameworkElement container)
    {
        for (DependencyObject? node = text; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement fe && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(fe) is { } clip
                && !clip.Bounds.IsEmpty && clip.Bounds.Width + 0.5 < fe.RenderSize.Width)
                return true;
            if (ReferenceEquals(node, container)) return false;
        }
        return false;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
