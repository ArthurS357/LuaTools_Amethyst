using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>The Settings choice for the window's close button: tray (default), quit, or close Steam and quit.
/// No test here looks for, starts or stops a real Steam.</summary>
[Collection(ThemeHostCollection.Name)]
public sealed class WindowCloseChoiceTests(ThemeHost host) : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    private string SettingsFile => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    // ── Persistence ──

    [Fact]
    public void With_nothing_saved_the_window_minimizes_to_the_tray()
    {
        new SettingsService(_dir).CloseChoice.Should().Be(CloseChoice.Tray);
        File.Exists(SettingsFile).Should().BeFalse();
    }

    [Theory]
    [InlineData("""{ "MinimizeToTray": false }""", CloseChoice.App)]
    [InlineData("""{ "MinimizeToTray": true }""", CloseChoice.Tray)]
    [InlineData("""{ "MinimizeToTray": true, "CloseSteamWithWindow": true }""", CloseChoice.Tray)]
    public void A_saved_settings_file_never_starts_closing_Steam_on_its_own(string json, CloseChoice expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsFile, json);

        new SettingsService(_dir).CloseChoice.Should().Be(expected);
    }

    [Theory]
    [InlineData(CloseChoice.Tray)]
    [InlineData(CloseChoice.App)]
    [InlineData(CloseChoice.AppAndSteam)]
    public void The_choice_survives_a_reload(CloseChoice choice)
    {
        _ = new SettingsService(_dir) { CloseChoice = choice };

        var reloaded = new SettingsService(_dir);

        reloaded.CloseChoice.Should().Be(choice);
        reloaded.MinimizeToTray.Should().Be(choice == CloseChoice.Tray);
    }

    [Fact]
    public void Every_saved_setting_counts_when_deciding_whether_the_file_is_empty()
    {
        // A field left out of that check is deleted with the file when it is the user's only change.
        string source = Source("Services/SettingsService.cs");

        var missing = typeof(AppSettings).GetProperties()
            .Where(p => p.CanWrite && !source.Contains($"_settings.{p.Name} is null", StringComparison.Ordinal))
            .Select(p => p.Name);

        missing.Should().BeEmpty();
    }

    // ── Decisions ──

    [Theory]
    [InlineData(CloseChoice.Tray, false, true)]
    [InlineData(CloseChoice.Tray, true, true)]
    [InlineData(CloseChoice.App, false, false)]
    [InlineData(CloseChoice.App, true, true)]
    [InlineData(CloseChoice.AppAndSteam, false, false)]
    [InlineData(CloseChoice.AppAndSteam, true, false)]
    public void The_window_stays_in_the_tray(CloseChoice choice, bool trayLocked, bool expected) =>
        TrayService.KeepsInTray(choice, trayLocked).Should().Be(expected);

    [Theory]
    [InlineData(CloseChoice.AppAndSteam, false, true, true)]
    [InlineData(CloseChoice.AppAndSteam, false, false, false)]
    [InlineData(CloseChoice.AppAndSteam, true, true, false)]
    [InlineData(CloseChoice.App, false, true, false)]
    [InlineData(CloseChoice.Tray, false, true, false)]
    public void Steam_is_closed_only_for_the_users_close_button(
        CloseChoice choice, bool quitting, bool steamRunning, bool expected) =>
        TrayService.ClosesSteam(choice, quitting, () => steamRunning).Should().Be(expected);

    [Fact]
    public void Every_programmatic_quit_marks_itself_so_it_never_closes_Steam()
    {
        var calls = Source("App.xaml.cs").Split('\n')
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Where(line => Regex.IsMatch(line, @"(?<![\w.])Shutdown\("));

        calls.Should().ContainSingle("only Quit may call Shutdown").Which.Should().Contain("Shutdown(exitCode)");
    }

    // ── The close itself ──

    [Fact]
    public async Task Closing_with_Steam_to_stop_hides_at_once_and_quits_after_the_stop()
    {
        var (icon, window) = (new FakeTrayIcon(), new FakeTrayWindow());
        var stopped = new TaskCompletionSource();
        int stops = 0;
        var service = new TrayService(icon, window, () => false,
            steamStopForClose: () => () => { stops++; return stopped.Task; });
        window.OnClose = service.HandleCloseRequest;

        service.HandleCloseRequest().Should().Be(WindowCloseAction.HideToTray);

        window.Hides.Should().Be(1);
        icon.Visible.Should().BeFalse();
        await Until(() => stops == 1);
        window.Shutdowns.Should().Be(0, "the app waits until Steam was asked to close");

        stopped.SetResult();
        await Until(() => window.Shutdowns == 1);
        icon.DisposeCalls.Should().Be(1);
    }

    [Fact]
    public async Task A_Steam_stop_that_fails_still_quits()
    {
        var window = new FakeTrayWindow();
        var service = new TrayService(new FakeTrayIcon(), window, () => false,
            steamStopForClose: () => () => Task.FromException(new IOException("no Steam")));
        window.OnClose = service.HandleCloseRequest;

        service.HandleCloseRequest();

        await Until(() => window.Shutdowns == 1);
    }

    [Fact]
    public void With_no_Steam_to_stop_the_app_just_closes()
    {
        var window = new FakeTrayWindow();
        var service = new TrayService(new FakeTrayIcon(), window, () => false, steamStopForClose: () => null);

        service.HandleCloseRequest().Should().Be(WindowCloseAction.Shutdown);

        window.Shutdowns.Should().Be(1);
    }

    [Fact]
    public void The_tray_Exit_keeps_its_own_Steam_rule()
    {
        var (icon, window) = (new FakeTrayIcon(), new FakeTrayWindow());
        int stops = 0;
        var service = new TrayService(icon, window, () => false,
            steamStopForClose: () => () => { stops++; return Task.CompletedTask; });
        window.OnClose = service.HandleCloseRequest;

        icon.RaiseExit();

        window.Shutdowns.Should().Be(1);
        stops.Should().Be(0);
    }

    // ── Settings ──

    [Fact]
    public void The_Settings_list_shows_and_saves_the_choice()
    {
        var store = new SettingsService(_dir);
        var vm = new SettingsViewModel(store, new AuthService(), new SteamService(store), new HubcapService());
        int shown = 0;
        vm.RequestShowWindow = () => shown++;

        host.On(_ =>
        {
            var view = CompiledBaml.LoadView("Views/SettingsView.xaml");
            var picker = (ComboBox)LogicalTreeHelper.FindLogicalNode(view, "CloseChoicePicker");
            picker.DataContext = vm;
            picker.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded); // bind

            AutomationProperties.GetName(picker).Should().Be(Strings.Settings_CloseAction);
            picker.Items.Cast<ComboBoxItem>().Select(i => i.Content).Should().Equal(
                Strings.Settings_MinimizeToTray, Strings.Settings_CloseAction_App,
                Strings.Settings_CloseAction_AppAndSteam);
            picker.SelectedIndex.Should().Be((int)CloseChoice.Tray);

            picker.SelectedIndex = (int)CloseChoice.AppAndSteam;
            store.CloseChoice.Should().Be(CloseChoice.AppAndSteam);
            shown.Should().Be(1, "leaving the tray option restores a window hidden there");

            picker.SelectedIndex = -1;
            store.CloseChoice.Should().Be(CloseChoice.AppAndSteam);
        });
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
            await Task.Delay(10);
        done().Should().BeTrue();
    }

    private static string Source(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "LuaToolsGui", file));
    }
}
