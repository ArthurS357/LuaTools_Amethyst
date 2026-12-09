using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Audit 1.10.6 M2: Home, the Plugin page and the Steam-open auto-update each keep their own busy flag, so the
/// service is the one place that can stop two of them writing the same Steam-root loader slot and frontend
/// folder at once. A request made while another runs is refused before it touches anything.
/// </summary>
public sealed class PluginOperationGateTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public PluginOperationGateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    /// <summary>No Steam, no GitHub, no removal policy: a request that got past the gate would throw on them.</summary>
    private PluginInstallerService Service() =>
        new(null!, null!, null!, null!, new SettingsService(_dir), null!, null!, null!,
            NullLogger<PluginInstallerService>.Instance);

    [Fact]
    public async Task Install_switch_and_uninstall_are_refused_while_another_operation_runs()
    {
        var svc = Service();
        var release = new TaskCompletionSource<(bool ok, string? error)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = svc.RunExclusiveAsync(() => release.Task);

        var install = await svc.InstallAsync(progress: null).WaitAsync(Timeout);
        var switchSource = await svc.InstallSourceAsync(AppConfig.PluginSources[^1], progress: null).WaitAsync(Timeout);
        var uninstall = await svc.UninstallAsync().WaitAsync(Timeout);

        new[] { install, switchSource, uninstall }.Should().AllSatisfy(refused =>
        {
            refused.ok.Should().BeFalse();
            refused.error.Should().Be(PluginInstallerService.BusyText);
        });

        release.SetResult((true, null));
        (await running.WaitAsync(Timeout)).ok.Should().BeTrue("the operation already running is not disturbed");
    }

    [Fact]
    public async Task A_failed_operation_releases_the_gate()
    {
        var svc = Service();

        Func<Task> syncFailing = () => svc.RunExclusiveAsync(() => throw new IOException("disk gone"));
        await syncFailing.Should().ThrowAsync<IOException>();

        Func<Task> asyncFailing = () => svc.RunExclusiveAsync(async () =>
        {
            await Task.Yield();
            throw new IOException("async disk gone");
        });
        await asyncFailing.Should().ThrowAsync<IOException>();

        var next = await svc.RunExclusiveAsync(() => Task.FromResult<(bool ok, string? error)>((true, null)));
        next.ok.Should().BeTrue("a throw must not leave every later install refused as busy");
    }

    [Fact]
    public void Busy_text_uses_the_dedicated_plugin_resource()
    {
        PluginInstallerService.BusyText.Should().Be(LuaToolsGui.Resources.Strings.Plugin_Err_OperationInProgress);
        PluginInstallerService.BusyText.Should().NotBeNullOrWhiteSpace();
        PluginInstallerService.BusyText.Should().NotContain("{0}");
        PluginInstallerService.BusyText.Should().NotBe(
            string.Format(LuaToolsGui.Resources.Strings.Cleanup_Err_OperationInProgress, LuaToolsGui.Resources.Strings.Plugin_Toast_Title),
            "plugin busy errors must not reuse the game cleanup message");
    }
}
