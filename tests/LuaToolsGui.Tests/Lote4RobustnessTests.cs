using System.IO;
using System.Reflection;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>Writes that must never leave half a file, and a loader swap that must never leave Steam closed
/// or a proxy without its target.</summary>
public sealed class Lote4RobustnessTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public Lote4RobustnessTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private string P(string name) => Path.Combine(_dir, name);

    private string Existing(string name, string content)
    {
        File.WriteAllText(P(name), content);
        return P(name);
    }

    /// <summary>Open the way a scanner holds a file: it refuses a rename over it, but an in-place write
    /// would still get through and truncate it.</summary>
    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    [Fact]
    public void The_plugin_install_record_is_replaced_whole_or_not_at_all()
    {
        string path = Existing("installed.json", "{\"Tag\":\"old\"}");
        var type = typeof(PluginInstallerService).GetNestedType("Manifest", BindingFlags.NonPublic)!;
        var write = typeof(PluginInstallerService).GetMethod("WriteManifest",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var manifest = Activator.CreateInstance(type);

        using (Hold(path))
        {
            var refused = () => write.Invoke(null, [path, manifest]);
            refused.Should().Throw<TargetInvocationException>();
        }

        File.ReadAllText(path).Should().Be("{\"Tag\":\"old\"}");
        write.Invoke(null, [path, manifest]);
        File.ReadAllText(path).Should().Contain("\"Tag\":null");
        Directory.GetFiles(_dir, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public void The_amethysttool_install_record_is_replaced_whole_or_not_at_all()
    {
        string gone = P("backup-that-was-deleted").Replace("\\", "\\\\");
        string original = $"{{\"Tag\":\"v1\",\"BackupDirectory\":\"{gone}\"}}";
        string path = Existing("installed.json", original);

        using (Hold(path))
            AmethystToolService.LiveBackupDirectory(path).Should().BeNull();

        File.ReadAllText(path).Should().Be(original);
        AmethystToolService.LiveBackupDirectory(path);
        File.ReadAllText(path).Should().NotContain("backup-that-was-deleted").And.Contain("v1");
        Directory.GetFiles(_dir, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task A_cover_is_written_whole_or_not_at_all()
    {
        string path = Existing("730.jpg", "old cover");

        using (Hold(path))
        {
            var refused = () => CoverCache.SaveCoverAsync(path, [1, 2, 3], CancellationToken.None);
            await refused.Should().ThrowAsync<Exception>();
        }

        File.ReadAllText(path).Should().Be("old cover");
        await CoverCache.SaveCoverAsync(path, [1, 2, 3], CancellationToken.None);
        File.ReadAllBytes(path).Should().Equal(1, 2, 3);
        Directory.GetFiles(_dir, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public void A_real_dll_that_cannot_be_copied_leaves_the_proxy_untouched()
    {
        string proxySource = Existing("proxy.new", "new proxy");
        string system = Existing("system.dll", "system");
        string proxy = Existing("winmm.dll", "old proxy");
        string real = Existing("winmm_real.dll", "old real");

        using (new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var swap = () => PluginInstallerService.CopyLoaderSlot(proxySource, proxy, system, real);
            swap.Should().Throw<IOException>();
        }

        File.ReadAllText(proxy).Should().Be("old proxy");
        PluginInstallerService.CopyLoaderSlot(proxySource, proxy, system, real);
        File.ReadAllText(proxy).Should().Be("new proxy");
        File.ReadAllText(real).Should().Be("system");
    }

    [Theory]
    [InlineData(true, false, "stop,swap,start")]
    [InlineData(true, true, "stop,swap,start")]
    [InlineData(false, false, "stop,swap")]
    [InlineData(false, true, "stop,swap")]
    public async Task Steam_comes_back_after_the_swap_only_if_it_was_running(bool wasRunning, bool fails, string expected)
    {
        var calls = new List<string>();

        var run = () => PluginInstallerService.WithSteamStoppedAsync(wasRunning,
            () => calls.Add("stop"),
            () =>
            {
                calls.Add("swap");
                return fails ? Task.FromException(new IOException("copy failed")) : Task.CompletedTask;
            },
            () => calls.Add("start"),
            CancellationToken.None);

        if (fails) await run.Should().ThrowAsync<IOException>();
        else await run();
        string.Join(",", calls).Should().Be(expected);
    }

    [Fact]
    public async Task A_cancelled_swap_does_not_start_Steam_again()
    {
        using var cts = new CancellationTokenSource();
        int starts = 0;

        var run = () => PluginInstallerService.WithSteamStoppedAsync(true, () => { },
            async () =>
            {
                await cts.CancelAsync();
                cts.Token.ThrowIfCancellationRequested();
            },
            () => starts++, cts.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        starts.Should().Be(0);
    }
}
