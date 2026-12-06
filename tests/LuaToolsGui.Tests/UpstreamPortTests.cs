using System.IO;
using System.Net.Http;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Fixes taken from upstream madoiscool/LuaTools after the 2026-12-05 triage, rewritten for this fork.
/// No network, no Steam, no process is started.
/// </summary>
public sealed class UpstreamPortTests
{
    // ── 1. Steam never inherits this app's working directory (upstream e2f3c79) ─────────────────────
    // A child started without WorkingDirectory inherits ours, the Velopack install folder, and Steam holds
    // that handle for as long as it runs, so the updater/uninstaller cannot replace or remove the folder.

    [Fact]
    public void Steam_is_started_from_its_own_folder()
    {
        var psi = SteamService.SteamStartInfo(@"C:\Steam\steam.exe", @"C:\Steam");

        psi.FileName.Should().Be(@"C:\Steam\steam.exe");
        psi.UseShellExecute.Should().BeTrue();
        psi.WorkingDirectory.Should().Be(@"C:\Steam");
    }

    [Theory]
    [InlineData("steam://rungameid/730")]
    [InlineData("steam://nav/games/details/730")]
    [InlineData("https://steamdb.info/app/730/")]
    public void A_shell_open_gets_a_neutral_working_directory_not_the_app_folder(string target)
    {
        var psi = SteamService.ShellOpenStartInfo(target);

        psi.FileName.Should().Be(target);
        psi.UseShellExecute.Should().BeTrue();
        psi.WorkingDirectory.Should().NotBeNullOrEmpty("empty means the child inherits the install folder");
        Directory.Exists(psi.WorkingDirectory).Should().BeTrue();
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(psi.WorkingDirectory))
            .Should().NotBeEquivalentTo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    }

    // ── 2. An update check that reached no repo says so (upstream e2f3c79, UpdateCheckResult) ─────
    // Before, every failure fell through silently and About reported "You are on the latest version."

    private static readonly string[] TwoRepos = ["https://github.com/a/one", "https://github.com/a/two"];

    [Fact]
    public async Task Every_repo_unreachable_is_Failed_not_up_to_date()
    {
        var (result, _, info) = await UpdateService.StageFirstAsync<string>(
            TwoRepos, _ => throw new HttpRequestException("offline"), (_, _) => Task.CompletedTask);

        result.Should().Be(UpdateCheckResult.Failed);
        info.Should().BeNull();
    }

    [Fact]
    public async Task A_reachable_backup_with_nothing_new_is_up_to_date()
    {
        var (result, _, info) = await UpdateService.StageFirstAsync(
            TwoRepos, i => i == 0 ? throw new HttpRequestException("down") : Task.FromResult<string?>(null),
            (_, _) => Task.CompletedTask);

        result.Should().Be(UpdateCheckResult.UpToDate);
        info.Should().BeNull();
    }

    [Fact]
    public async Task The_primary_that_has_an_update_stages_it_and_the_backup_is_never_asked()
    {
        var checkedRepos = new List<int>();
        var downloaded = new List<int>();

        var (result, index, info) = await UpdateService.StageFirstAsync(
            TwoRepos,
            i => { checkedRepos.Add(i); return Task.FromResult<string?>("1.10.1"); },
            (i, _) => { downloaded.Add(i); return Task.CompletedTask; });

        result.Should().Be(UpdateCheckResult.Ready);
        index.Should().Be(0);
        info.Should().Be("1.10.1");
        checkedRepos.Should().Equal(0);
        downloaded.Should().Equal(0);
    }

    [Fact]
    public async Task A_failed_download_falls_through_to_the_backup()
    {
        var (result, index, _) = await UpdateService.StageFirstAsync(
            TwoRepos, _ => Task.FromResult<string?>("1.10.1"),
            (i, _) => i == 0 ? throw new IOException("disk") : Task.CompletedTask);

        result.Should().Be(UpdateCheckResult.Ready);
        index.Should().Be(1);
    }

    [Fact]
    public async Task An_integrity_refusal_is_Failed_and_no_backup_is_consulted()
    {
        var checkedRepos = new List<int>();

        var (result, index, info) = await UpdateService.StageFirstAsync(
            TwoRepos,
            i => { checkedRepos.Add(i); return Task.FromResult<string?>("1.10.1"); },
            (_, _) => throw new InvalidOperationException("wrapped", new UpdateIntegrityException("digest mismatch")));

        result.Should().Be(UpdateCheckResult.Failed);
        index.Should().Be(-1, "-1 is what makes CheckAndStageAsync drop an update staged earlier");
        info.Should().BeNull();
        checkedRepos.Should().Equal(0);
    }

    [Fact]
    public async Task A_reachable_primary_with_nothing_new_stops_and_the_backup_is_never_asked()
    {
        var checkedRepos = new List<int>();

        var (result, _, _) = await UpdateService.StageFirstAsync(
            TwoRepos, i => { checkedRepos.Add(i); return Task.FromResult<string?>(null); },
            (_, _) => Task.CompletedTask);

        result.Should().Be(UpdateCheckResult.UpToDate);
        checkedRepos.Should().Equal(0);
    }

    // ── 3. No other shell launch bypasses the working-directory fix ─────────────────────────────────
    // Registered exception: the netsh urlacl call (runas, waits at most 3 s). Anything else must go through
    // ShellOpenStartInfo or set its own WorkingDirectory (explorer.exe /select does, since 1.10.1).

    [Fact]
    public void Every_shell_launch_sets_a_working_directory_or_is_a_registered_exception()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln"))) dir = dir.Parent;
        string src = Path.Combine(dir!.FullName, "src");
        char sep = Path.DirectorySeparatorChar;

        var bare = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}"))
            .SelectMany(f => File.ReadLines(f).Select(line => (File: Path.GetFileName(f), Text: line.TrimStart())))
            .Where(h => !h.Text.StartsWith("//", StringComparison.Ordinal))
            .Where(h => h.Text.Contains("UseShellExecute = true", StringComparison.Ordinal)
                        && !h.Text.Contains("WorkingDirectory", StringComparison.Ordinal))
            .Select(h => h.File)
            .ToList();

        bare.Should().BeEquivalentTo(["HttpServerService.cs"]);
    }
}
