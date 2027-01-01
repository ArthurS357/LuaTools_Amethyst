using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>Skipped, and reported as such, where there is no Explorer desktop to ask (a CI service session).</summary>
public sealed class DesktopShellFactAttribute : FactAttribute
{
    public DesktopShellFactAttribute()
    {
        if (GetShellWindow() == 0) Skip = "no Explorer desktop in this session";
    }

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
}

/// <summary><see cref="SteamService.LaunchedPid"/> is process-wide, so the tests that set it run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LaunchedSteamCollection
{
    public const string Name = "launched steam pid";
}

/// <summary>
/// Starting Steam from a process that prefers System32 DLLs (upstream issue 167). The launch, the mitigation
/// and the process lookup are faked: nothing here starts Steam or changes this process's mitigations.
/// </summary>
[Collection(LaunchedSteamCollection.Name)]
public sealed class SteamCompatLaunchTests : IDisposable
{
    // Spaces, a comma, an ampersand and parentheses: none of them may need quoting on the way to Steam.
    private readonly string _root = Directory.CreateTempSubdirectory("lt steam (x86), a & b ").FullName;
    private readonly SettingsService _settings;
    private readonly List<(ProcessStartInfo Info, bool ViaShell)> _launches = [];

    public SteamCompatLaunchTests()
    {
        File.WriteAllBytes(Path.Combine(_root, "steam.exe"), []);
        _settings = new SettingsService(Path.Combine(_root, "settings"));
        _settings.SteamPathOverride = _root;
        SteamService.LaunchedPid = null;
    }

    public void Dispose()
    {
        SteamService.LaunchedPid = null;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* a child that has not exited yet still stands in the folder */ }
    }

    /// <summary>Each lookup of the running Steam takes the next snapshot; the last one repeats.</summary>
    private SteamService Steam(bool prefersSystem32, int[][] pidSnapshots)
    {
        var snapshots = new Queue<int[]>(pidSnapshots);
        return new SteamService(_settings)
        {
            PrefersSystem32 = () => prefersSystem32,
            Launch = (info, viaShell) => { _launches.Add((info, viaShell)); return null; },
            SteamPids = () => snapshots.Count > 1 ? snapshots.Dequeue() : snapshots.Peek(),
            SteamAppearTimeout = TimeSpan.FromMilliseconds(300),
        };
    }

    [Theory]
    [InlineData(0x0u, false)]
    [InlineData(0x1u, false)] // NoRemoteImages
    [InlineData(0x2u, false)] // NoLowMandatoryLabelImages
    [InlineData(0x4u, true)]
    [InlineData(0x7u, true)]
    public void Only_the_third_image_load_bit_means_System32_first(uint flags, bool expected) =>
        SteamService.HasPreferSystem32Images(flags).Should().Be(expected);

    [Fact]
    public void Without_the_mitigation_Steam_is_started_directly_from_its_folder()
    {
        var steam = Steam(prefersSystem32: false, [[]]);

        steam.StartSteam().Should().BeTrue();

        var (info, viaShell) = _launches.Should().ContainSingle().Subject;
        viaShell.Should().BeFalse();
        info.FileName.Should().Be(SteamService.SteamExePathFor(steam.EffectivePath!));
        info.UseShellExecute.Should().BeTrue();
        info.WorkingDirectory.Should().Be(steam.EffectivePath);
        info.Arguments.Should().BeEmpty();
    }

    [Fact]
    public void With_the_mitigation_the_desktop_shell_starts_the_same_file_in_the_same_folder()
    {
        var steam = Steam(prefersSystem32: true, [[], [Environment.ProcessId]]);

        steam.StartSteam().Should().BeTrue();

        var (info, viaShell) = _launches.Should().ContainSingle().Subject;
        viaShell.Should().BeTrue();
        info.FileName.Should().Be(SteamService.SteamExePathFor(steam.EffectivePath!), "the path travels unquoted");
        info.Arguments.Should().BeEmpty();
        info.WorkingDirectory.Should().Be(steam.EffectivePath, "the engine takes the current directory as the Steam folder");
        SteamService.LaunchedPid.Should().Be(Environment.ProcessId, "the tray Exit closes a Steam this app started");
    }

    [Fact]
    public void A_Steam_already_running_is_poked_and_never_claimed()
    {
        var steam = Steam(prefersSystem32: true, [[Environment.ProcessId]]);

        steam.StartSteam().Should().BeTrue();

        _launches.Should().ContainSingle().Which.ViaShell.Should().BeTrue();
        SteamService.LaunchedPid.Should().BeNull();
    }

    [Fact]
    public void A_shell_launch_after_which_no_Steam_appears_is_a_failure()
    {
        var steam = Steam(prefersSystem32: true, [[]]);

        steam.StartSteam().Should().BeFalse();

        SteamService.LaunchedPid.Should().BeNull();
    }

    [Fact]
    public void A_Steam_that_is_gone_again_at_once_is_not_claimed()
    {
        var steam = Steam(prefersSystem32: true, [[], [4242], []]);

        steam.StartSteam().Should().BeTrue();

        SteamService.LaunchedPid.Should().BeNull();
    }

    [Theory]
    [InlineData("steam://store/730", true, false, true)]
    [InlineData("STEAM://nav/games/details/730", true, false, true)]
    [InlineData("steam://store/730", false, false, false)]
    [InlineData("steam://store/730", true, true, false)]
    [InlineData("https://steamdb.info/app/730/", true, false, false)]
    public void A_link_goes_through_the_shell_only_when_it_would_start_a_mitigated_Steam(
        string url, bool prefersSystem32, bool steamRunning, bool expectShell)
    {
        SteamService.OpenUrl(url, () => prefersSystem32, () => steamRunning,
            (start, shell) => { _launches.Add((start, shell)); return null; });

        var (info, viaShell) = _launches.Should().ContainSingle().Subject;
        viaShell.Should().Be(expectShell);
        info.FileName.Should().Be(url);
        info.Arguments.Should().BeEmpty();
        info.WorkingDirectory.Should().Be(expectShell ? "" : Environment.SystemDirectory);
    }

    // The desktop-shell call is late-bound COM, so the compiler checks none of it. Run from a pool thread (MTA),
    // where StartSteam runs.
    [DesktopShellFact]
    public async Task The_desktop_shell_runs_a_file_with_the_arguments_and_folder_it_is_given()
    {
        // A relative output name: the file lands in _root only if the folder arrived, and exists only if the
        // arguments did. cmd.exe starts hidden.
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c cd > ran.txt")
        {
            WorkingDirectory = _root,
        };

        await Task.Run(() =>
        {
            Thread.CurrentThread.GetApartmentState().Should().Be(ApartmentState.MTA);
            SteamService.ShellExecuteFromDesktop(info, show: 0);
        });

        string ran = Path.Combine(_root, "ran.txt");
        var clock = Stopwatch.StartNew();
        while (!(File.Exists(ran) && new FileInfo(ran).Length > 0) && clock.Elapsed < TimeSpan.FromSeconds(15))
            await Task.Delay(50);
        File.Exists(ran).Should().BeTrue();
        await Task.Delay(200); // let cmd.exe leave the folder before Dispose deletes it
    }
}
