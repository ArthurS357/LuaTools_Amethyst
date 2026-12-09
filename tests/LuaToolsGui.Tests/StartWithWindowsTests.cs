using System.IO;
using System.Security;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Audit 1.10.6: "Start with Windows" used to stay on, and be saved on, when the Run key write was refused,
/// with nothing on screen. The registry is never touched here: the write goes through a fake.
/// </summary>
public sealed class StartWithWindowsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public StartWithWindowsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private (SettingsViewModel Vm, SettingsService Store, List<string> Errors, List<bool> Writes) Build(bool refuse)
    {
        var store = new SettingsService(_dir);
        var writes = new List<bool>();
        var vm = new SettingsViewModel(store, new AuthService(), new SteamService(store), new HubcapService())
        {
            WriteRunKey = enable =>
            {
                writes.Add(enable);
                if (refuse) throw new SecurityException("Requested registry access is not allowed.");
            },
        };
        var errors = new List<string>();
        vm.ReportError = errors.Add;
        return (vm, store, errors, writes);
    }

    [Fact]
    public void A_refused_write_puts_the_toggle_back_and_says_why()
    {
        var (vm, store, errors, _) = Build(refuse: true);

        vm.StartWithWindows = true;

        vm.StartWithWindows.Should().BeFalse("the switch must show what Windows will really do");
        store.StartWithWindows.Should().BeFalse("a setting that was never applied is not saved as on");
        errors.Should().ContainSingle().Which.Should().Contain("registry access is not allowed");
    }

    [Fact]
    public void An_applied_write_is_saved_without_an_error()
    {
        var (vm, store, errors, writes) = Build(refuse: false);

        vm.StartWithWindows = true;

        writes.Should().Equal(true);
        vm.StartWithWindows.Should().BeTrue();
        store.StartWithWindows.Should().BeTrue();
        errors.Should().BeEmpty();
    }

    // ── Startup reconcile: the registry is replaced by fakes, the real Run key is never read or written ──

    [Fact]
    public void Saved_on_with_the_entry_missing_registers_it_again()
    {
        var writes = new List<bool>();

        SettingsViewModel.ReconcileRunKey(saved: true, isRegistered: () => false, write: writes.Add);

        writes.Should().Equal(true);
    }

    [Fact]
    public void Saved_on_with_the_entry_present_is_left_alone()
    {
        var writes = new List<bool>();

        SettingsViewModel.ReconcileRunKey(saved: true, isRegistered: () => true, write: writes.Add);

        writes.Should().BeEmpty();
    }

    [Fact]
    public void Saved_off_never_reads_or_writes_the_key()
    {
        bool read = false;
        var writes = new List<bool>();

        SettingsViewModel.ReconcileRunKey(saved: false, isRegistered: () => read = true, write: writes.Add);

        read.Should().BeFalse();
        writes.Should().BeEmpty("a saved off must not remove or add an entry the user may manage by hand");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_registry_that_refuses_is_swallowed_and_logged_not_thrown(bool failsOnRead)
    {
        Action act = () => SettingsViewModel.ReconcileRunKey(
            saved: true,
            isRegistered: () => failsOnRead ? throw new SecurityException("denied") : false,
            write: _ => throw new SecurityException("denied"));

        act.Should().NotThrow("a failing registry must never block the start");
        TestLogRedirect.ReadLog().Should().Contain("run-at-startup reconcile failed");
    }
}
