using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The modernized Settings page with its two child sections, rendered for real: layout at the minimum and a
/// desktop height, the virtualized backup list, the critical flows still wired to their buttons, and a live
/// accent switch. No network (404 stub), everything under %TEMP%, Steam control stubbed.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class SettingsPanelUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-settings-panel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed record Page(
        SettingsView View, SettingsViewModel Settings, BackupCleanupViewModel Backups, ManifestBackupViewModel Manifest);

    private Page Build()
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var handler = new NotFoundHandler();
        var store = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var steam = new SteamService(store);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var toast = new ToastService();
        var settings = new SettingsViewModel(store, new AuthService(handler, Path.Combine(_root, "auth.dat")), steam,
            new HubcapService(handler, TimeSpan.FromSeconds(5)));
        var backups = new BackupCleanupViewModel(new BackupService(), steam, toast,
            new LaunchOptionsService(() => Path.Combine(steamRoot, "appcache", "appinfo.vdf"), () => false, () => { }, () => { },
                new LaunchModStore(Path.Combine(_root, "launchmods.json")), Path.Combine(_root, "appinfo-backup")));
        var installer = new LuaInstaller(steam, store, cache, new LuaVault(() => steam.StPlugInDir, Path.Combine(_root, "vault")));
        var manifest = new ManifestBackupViewModel(store, new ManifestBackupService(
            store, steam, installer, new SteamAppListCache(Path.Combine(_root, "applist.json"), handler), toast));
        return new Page(new SettingsView(settings, backups, manifest), settings, backups, manifest);
    }

    [Theory]
    [InlineData(560)]
    [InlineData(760)]
    public void Settings_lays_out_scrollable_at_min_and_desktop_heights_with_every_critical_flow_wired(int height)
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                window = Offscreen(page.View, 760, height);
                window.Show();
                window.UpdateLayout();
                Flush();

                var content = page.View.ContentHost;
                content.MaxWidth.Should().Be(960, "Settings shares the 960 px column of the other pages");
                content.Opacity.Should().Be(1, "reduced motion lands the entrance at rest");
                content.ActualWidth.Should().BeGreaterThan(0);

                // Nothing is cut: the page scrolls instead of squeezing a section to zero.
                var scroller = Descendant<ScrollViewer>(page.View);
                scroller.ScrollableHeight.Should().BeGreaterThan(0, $"the page scrolls at {height} px instead of squeezing sections");
                page.View.ManifestBackupSection.ActualHeight.Should().BeGreaterThan(0);
                page.View.BackupsSection.ActualHeight.Should().BeGreaterThan(0);

                // Manifest backup (run all, verify, cancel) and the appinfo rescue stay bound to their commands.
                HasButtonFor(page.View, page.Manifest.BackupAllCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Manifest.VerifyCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Manifest.CancelRunCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Backups.ClearAppInfoCommand).Should().BeTrue();
                HasButtonFor(page.View, page.Backups.DeleteSelectedCommand).Should().BeTrue();
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void The_backup_list_virtualizes_inside_its_bounded_height()
    {
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var page = Build();
                window = Offscreen(page.View, 900, 760);
                window.Show();
                window.UpdateLayout();
                Flush(); // let the Loaded rescan (empty Steam root) finish first

                for (int i = 0; i < 120; i++)
                    page.Backups.Entries.Add(new BackupEntryViewModel(new BackupEntry(
                        $"AmethystTool-backup-{i}", Path.Combine(_root, $"b{i}"), DateTime.UtcNow, 10, 1, BackupKind.AmethystTool)));
                window.UpdateLayout();
                Flush();

                var list = page.View.BackupsSection.BackupList;
                VirtualizingPanel.GetIsVirtualizing(list).Should().BeTrue();
                list.ActualHeight.Should().BeLessThanOrEqualTo(240);
                list.ItemContainerGenerator.ContainerFromIndex(0).Should().NotBeNull();
                list.ItemContainerGenerator.ContainerFromIndex(119).Should().BeNull("120 rows in 240 px must not all be realized");
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void Settings_follows_a_live_accent_switch()
    {
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                var page = Build();
                window = Offscreen(page.View, 760, 700);
                window.Show();
                window.UpdateLayout();

                // The Hubcap link paints with AccentBrush: what the page shows must follow the switch.
                var link = Logical<System.Windows.Documents.Hyperlink>(page.View);
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Green);
                window.UpdateLayout();
                var green = ((SolidColorBrush)link.Foreground).Color;
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Red);
                window.UpdateLayout();
                var red = ((SolidColorBrush)link.Foreground).Color;

                red.Should().NotBe(green);
                red.Should().Be(((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color);
                page.View.ContentHost.ActualHeight.Should().BeGreaterThan(0, "the page survives a live repaint");
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
            });
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

    private static Window Offscreen(UIElement content, double width, double height) => new()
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

    private static bool HasButtonFor(DependencyObject root, System.Windows.Input.ICommand command) =>
        LogicalAll(root).OfType<Button>().Any(b => ReferenceEquals(b.Command, command));

    private static T Logical<T>(DependencyObject root) where T : DependencyObject =>
        LogicalAll(root).OfType<T>().First();

    private static IEnumerable<DependencyObject> LogicalAll(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
        }
    }

    private static T Descendant<T>(DependencyObject root) where T : DependencyObject =>
        VisualTreeHelpers.FindDescendant<T>(root) ?? throw new InvalidOperationException($"no {typeof(T).Name}");
}
