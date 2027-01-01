using System.Diagnostics;
using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// SteamStub behind a launcher (upstream PR #77): the launch config names only the launcher, so the game folder is
/// run through Steamless when nothing in the launch config had DRM. The runner stands in for Steamless.
/// </summary>
public sealed class SteamlessFallbackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _run = [];

    public SteamlessFallbackTests() => Directory.CreateDirectory(Game);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private string Game => Path.Combine(_dir, "Game");

    private void Exe(string relative)
    {
        string path = Path.Combine(Game, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "original");
    }

    /// <summary>Steamless writes "&lt;exe&gt;.unpacked.exe" only for an exe that has SteamStub.</summary>
    private Task<SteamlessResult> Patch(string[] launch, string? stub = "game.exe",
        Action<string>? onRun = null, CancellationToken ct = default) =>
        SteamlessService.PatchInstallAsync(Game, launch, (exe, _) =>
        {
            string name = Path.GetFileName(exe);
            _run.Add(name);
            onRun?.Invoke(name);
            if (name == stub) File.WriteAllText(exe + ".unpacked.exe", "patched");
            return Task.CompletedTask;
        }, ct);

    [Fact]
    public async Task A_launcher_without_drm_sends_the_run_to_the_rest_of_the_folder_once()
    {
        Exe("start.exe");
        Exe(@"bin\game.exe");
        Exe("vcredist_x64.exe");

        var result = await Patch(["start.exe"]);

        result.Should().Be(new SteamlessResult(1, 1, 2, null));
        _run.Should().Equal("start.exe", "game.exe"); // the launcher is not run twice, the redist not at all
        File.ReadAllText(Path.Combine(Game, "bin", "game.exe")).Should().Be("patched");
    }

    [Fact]
    public async Task A_patched_launch_exe_ends_the_run()
    {
        Exe("game.exe");
        Exe("other.exe");

        (await Patch(["game.exe"])).Should().Be(new SteamlessResult(1, 0, 1, null));

        _run.Should().Equal("game.exe");
    }

    [Fact]
    public async Task A_launch_exe_that_could_not_be_processed_ends_the_run()
    {
        Exe("start.exe");
        Exe("game.exe");

        var result = await Patch(["start.exe"], onRun: _ => throw new IOException("in use"));

        result.Should().Be(new SteamlessResult(0, 1, 1, null, Errored: 1));
        _run.Should().Equal("start.exe");
    }

    [Theory]
    [InlineData(true)] // the runner itself is cancelled
    [InlineData(false)] // cancelled after the launcher finished, before the folder is scanned
    public async Task A_cancelled_run_never_reaches_the_folder(bool throwInside)
    {
        Exe("start.exe");
        Exe("game.exe");
        using var cts = new CancellationTokenSource();

        Func<Task> run = () => Patch(["start.exe"], ct: cts.Token, onRun: _ =>
        {
            cts.Cancel();
            if (throwInside) cts.Token.ThrowIfCancellationRequested();
        });

        await run.Should().ThrowAsync<OperationCanceledException>();
        _run.Should().Equal("start.exe");
    }

    [Fact]
    public async Task Without_a_launch_exe_on_disk_the_folder_is_scanned()
    {
        Exe("game.exe");

        (await Patch(["missing.exe"])).Should().Be(new SteamlessResult(1, 0, 1, null));
    }

    [Fact]
    public async Task A_folder_with_nothing_to_run_says_so()
    {
        Exe("vcredist_x64.exe");

        (await Patch([])).Error.Should().Be("no-exe");

        _run.Should().BeEmpty();
    }

    [Fact]
    public async Task The_scan_does_not_follow_a_junction_out_of_the_game_folder()
    {
        Exe("start.exe");
        string outside = Path.Combine(_dir, "Outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "game.exe"), "original");
        string link = Path.Combine(Game, "link");
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        using (var mklink = Process.Start(start)!)
        {
            mklink.WaitForExit(10_000).Should().BeTrue();
            mklink.ExitCode.Should().Be(0, "a junction needs no elevation");
        }

        try
        {
            await Patch(["start.exe"]);

            _run.Should().Equal("start.exe");
            File.ReadAllText(Path.Combine(outside, "game.exe")).Should().Be("original");
        }
        finally { Directory.Delete(link); } // the link only, so Dispose never walks into its target
    }
}
