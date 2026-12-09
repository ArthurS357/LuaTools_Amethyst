using System.IO;
using System.Net;
using System.Net.Http;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Audit 1.10.6 M1: the Add page's overwrite gate. The download queue runs every item at once, so two updates
/// can reach the gate together. Each must get its own turn on the one overlay, under its own game's name (not
/// whatever game the page shows now), and cancelling one must never take down or orphan the other.
/// </summary>
public sealed class OverwriteConfirmGateTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
    private readonly string _stPlugIn;
    private readonly DownloadViewModel _vm;

    /// <summary>Every lookup the diff makes (app list, appdetails, steamcmd) answers 404: names fall back to ids.</summary>
    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public OverwriteConfirmGateTests()
    {
        string steamRoot = Path.Combine(_dir, "steam");
        _stPlugIn = Path.Combine(steamRoot, "config", "stplug-in");
        Directory.CreateDirectory(_stPlugIn);

        var settings = new SettingsService(_dir) { SteamPathOverride = steamRoot };
        var cache = new CacheService(Path.Combine(_dir, "cache"));
        var steam = new SteamService(settings);
        var installer = new LuaInstaller(steam, settings, cache, new LuaVault(() => steam.StPlugInDir, Path.Combine(_dir, "vault")));
        var appList = new SteamAppListCache(Path.Combine(_dir, "applist.json"), new OfflineHandler());
        var appInfo = new SteamAppInfoCache(cache, new OfflineHandler(), Path.Combine(_dir, "details"));
        var depotInfo = new SteamDepotInfo(new OfflineHandler());
        var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);

        // Only the overwrite gate runs here: the API, Hubcap, queue and job collaborators are never reached.
        _vm = new DownloadViewModel(null!, null!, settings, null!, null!, installer, appList, appInfo, null!,
            depotInfo, null!, drop, cache, null!, null!);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    /// <summary>A lua already installed for <paramref name="appId"/>, so its download needs the overwrite gate.</summary>
    private void Installed(long appId) =>
        File.WriteAllText(Path.Combine(_stPlugIn, $"{appId}.lua"), $"addappid({appId})\n");

    /// <summary>The same lua, staged: no diff rows, so nothing is resolved over the (offline) network.</summary>
    private DownloadedFile Staged(long appId)
    {
        string path = Path.Combine(_dir, "staged", Guid.NewGuid().ToString("N"), $"{appId}.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"addappid({appId})\n");
        return new DownloadedFile(path, Path.GetFileName(path));
    }

    private static async Task Until(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(because);
            await Task.Delay(20);
        }
    }

    private bool Showing(string game) => _vm.IsConfirmingOverwrite && (_vm.ConfirmTitle ?? "").Contains(game);

    [Fact]
    public async Task Overlay_names_the_downloaded_game_not_the_page()
    {
        Installed(730);

        var gate = _vm.ConfirmOverwriteAsync(Staged(730), 730, "Game A", CancellationToken.None);
        await Until(() => Showing("Game A"), "the overlay must name the game being replaced");

        _vm.ConfirmOverwriteCommand.Execute(null);
        (await gate.WaitAsync(Timeout)).Should().BeTrue();
        _vm.IsConfirmingOverwrite.Should().BeFalse();
    }

    [Fact]
    public async Task Second_update_waits_its_turn_and_the_first_is_never_orphaned()
    {
        Installed(730);
        Installed(440);

        var first = _vm.ConfirmOverwriteAsync(Staged(730), 730, "Game A", CancellationToken.None);
        await Until(() => Showing("Game A"), "the first overlay never opened");
        var second = _vm.ConfirmOverwriteAsync(Staged(440), 440, "Game B", CancellationToken.None);

        await Task.Delay(200);
        Showing("Game A").Should().BeTrue("the overlay on screen keeps answering for the first download");
        second.IsCompleted.Should().BeFalse("the second download waits for the overlay");

        _vm.ConfirmOverwriteCommand.Execute(null);
        (await first.WaitAsync(Timeout)).Should().BeTrue("the first download gets the answer it was shown");

        await Until(() => Showing("Game B"), "the second download never got its turn");
        _vm.CancelOverwriteCommand.Execute(null);
        (await second.WaitAsync(Timeout)).Should().BeFalse();
        _vm.IsConfirmingOverwrite.Should().BeFalse();
    }

    [Fact]
    public async Task Cancelling_the_shown_download_hands_the_overlay_to_the_next()
    {
        Installed(730);
        Installed(440);
        using var cancelFirst = new CancellationTokenSource();

        var first = _vm.ConfirmOverwriteAsync(Staged(730), 730, "Game A", cancelFirst.Token);
        await Until(() => Showing("Game A"), "the first overlay never opened");
        var second = _vm.ConfirmOverwriteAsync(Staged(440), 440, "Game B", CancellationToken.None);

        cancelFirst.Cancel();
        (await first.WaitAsync(Timeout)).Should().BeFalse();

        await Until(() => Showing("Game B"), "the next download's overlay must come up after a cancel");
        _vm.ConfirmOverwriteCommand.Execute(null);
        (await second.WaitAsync(Timeout)).Should().BeTrue();
    }

    [Fact]
    public async Task A_download_cancelled_while_waiting_leaves_the_shown_overlay_alone()
    {
        Installed(730);
        Installed(440);
        using var cancelSecond = new CancellationTokenSource();

        var first = _vm.ConfirmOverwriteAsync(Staged(730), 730, "Game A", CancellationToken.None);
        await Until(() => Showing("Game A"), "the first overlay never opened");
        var second = _vm.ConfirmOverwriteAsync(Staged(440), 440, "Game B", cancelSecond.Token);

        cancelSecond.Cancel();
        (await second.WaitAsync(Timeout)).Should().BeFalse("a download cancelled in line is declined, not installed");
        Showing("Game A").Should().BeTrue("the overlay on screen still belongs to the first download");

        _vm.ConfirmOverwriteCommand.Execute(null);
        (await first.WaitAsync(Timeout)).Should().BeTrue();
    }
}
