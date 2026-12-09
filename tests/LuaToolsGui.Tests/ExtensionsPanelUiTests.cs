using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Runtime UI and contract checks for the unified Extensions view hosting Mode and Plugin tabs
/// with the shared high-contrast segmented tab bar.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class ExtensionsPanelUiTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-extensions-panel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class FakePluginService(
        SteamService steam,
        GithubProxy gh,
        CacheService cache,
        SettingsService settings,
        DownloadNotice notice)
        : PluginInstallerService(
            steam, gh, null!, cache, settings, notice, null!, null!, NullLogger<PluginInstallerService>.Instance)
    {
        public int InstallCalls { get; private set; }
        public int StatusCalls { get; private set; }

        /// <summary>When set, every page load (unforced status call) waits on it, holding it "in flight".</summary>
        public TaskCompletionSource? Gate { get; set; }

        public override async Task<PluginStatus> GetStatusAsync(bool force = false, CancellationToken ct = default)
        {
            StatusCalls++;
            if (!force && Gate is { } gate) await gate.Task;
            // The forced refresh after Install reads the disk the install just wrote.
            return force && InstallCalls > 0 ? InstalledStatus : OfflineStatus;
        }

        private static PluginStatus InstalledStatus => new(
                FrontendInstalled: true,
                DllInstalled: true,
                DllMatches: true,
                InstalledTag: "v1.0.0",
                LatestTag: "v1.0.0",
                UpdateAvailable: false,
                MillenniumPresent: false,
                Offline: false,
                Port8080Busy: false,
                ActiveSource: AppConfig.DefaultPluginSource.Slug,
                Sources: []);

        private static PluginStatus OfflineStatus => new(
                FrontendInstalled: false,
                DllInstalled: false,
                DllMatches: false,
                InstalledTag: null,
                LatestTag: null,
                UpdateAvailable: false,
                MillenniumPresent: false,
                Offline: true,
                Port8080Busy: false,
                ActiveSource: AppConfig.DefaultPluginSource.Slug,
                Sources: []);

        public override Task<(bool ok, string? error)> InstallAsync(
            IProgress<double?>? progress, CancellationToken ct = default)
        {
            InstallCalls++;
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private sealed class FakeAmethystService(
        SteamService steam,
        GithubProxy gh,
        DownloadNotice notice,
        InstallManifestService manifests,
        PluginRemovalService removal,
        UnlockerService unlocker)
        : AmethystToolService(steam, gh, notice, manifests, removal, unlocker)
    {
        public bool Record { get; set; }
        public bool AutoMigrate { get; set; } = true;
        public bool DenuvoAliases { get; set; }

        public override bool IsInstalledLocally() => true;
        public override bool IsActive => true;
        public override bool CanUninstall => true;
        public override string? LastBackupDirectory => null;

        public int StatusCalls { get; private set; }

        /// <summary>When set, every status call waits on it, holding the Mode page load "in flight".</summary>
        public TaskCompletionSource? Gate { get; set; }

        public override async Task<AmethystToolStatus> GetStatusAsync(bool force = false, CancellationToken ct = default)
        {
            StatusCalls++;
            if (Gate is { } gate) await gate.Task;
            return new AmethystToolStatus(true, "v1.6.0", "v1.6.0", false, false);
        }

        public override bool? ReadDenuvoAliases() => DenuvoAliases;

        public override (bool Record, bool AutoMigrate)? ReadShadowSettings() => (Record, AutoMigrate);

        public override Task<(bool ok, string? error)> SetDenuvoAliasesAsync(bool enabled, CancellationToken ct = default)
        {
            DenuvoAliases = enabled;
            return Task.FromResult<(bool, string?)>((true, null));
        }

        public override Task<(bool ok, string? error)> SetShadowRecordAsync(bool enabled, CancellationToken ct = default)
        {
            Record = enabled;
            return Task.FromResult<(bool, string?)>((true, null));
        }

        public override Task<(bool ok, string? error)> SetShadowAutoMigrateAsync(bool enabled, CancellationToken ct = default)
        {
            AutoMigrate = enabled;
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private sealed record Panel(
        ExtensionsView View,
        ExtensionsViewModel Extensions,
        ModeView ModeView,
        ModeViewModel ModeVm,
        PluginView PluginView,
        PluginViewModel PluginVm,
        FakePluginService PluginService,
        FakeAmethystService AmethystService);

    private Panel Build()
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var handler = new NotFoundHandler();
        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var steam = new SteamService(settings);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var toast = new ToastService();
        var gh = new GithubProxy(handler);
        var notice = new DownloadNotice();
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice, manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var modeRemoval = new ModeRemovalService(unlocker, removal);
        var amethystSvc = new FakeAmethystService(steam, gh, notice, manifests, removal, unlocker);
        var pluginSvc = new FakePluginService(steam, gh, cache, settings, notice);

        var amethystVm = new AmethystToolViewModel(amethystSvc, toast);
        var modeVm = new ModeViewModel(unlocker, toast, steam, modeRemoval, amethystVm);
        var pluginVm = new PluginViewModel(pluginSvc, toast);
        var extensionsVm = new ExtensionsViewModel(settings: settings);

        var modeView = new ModeView(modeVm);
        var pluginView = new PluginView(pluginVm);
        var extensionsView = new ExtensionsView(extensionsVm, modeView, pluginView);
        return new Panel(extensionsView, extensionsVm, modeView, modeVm, pluginView, pluginVm, pluginSvc, amethystSvc);
    }

    [Fact]
    public async Task Extensions_switches_between_Mode_and_Plugin_tabs_and_preserves_toggles_and_confirm()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            Panel? panel = null;
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                panel = Build();
                window = Offscreen(panel.View, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();

                panel.Extensions.SelectedTab.Should().Be(ExtensionsTab.Mode);
                panel.View.ModeHost.IsVisible.Should().BeTrue();
                panel.View.PluginHost.IsVisible.Should().BeFalse();

                // Verify AmethystTool switches and Mode confirmation overlay inside the hosted ModeView.
                panel.ModeVm.InstallAmethystCommand.Execute(null);
                panel.ModeVm.IsConfirming.Should().BeTrue();
                panel.ModeVm.CancelConfirmCommand.Execute(null);
                panel.ModeVm.IsConfirming.Should().BeFalse();

                // Switch to Plugin tab via RadioButton.
                panel.View.TabPlugin.IsChecked = true;
                window.UpdateLayout();
                Flush();

                panel.Extensions.SelectedTab.Should().Be(ExtensionsTab.Plugin);
                panel.View.PluginHost.IsVisible.Should().BeTrue();
                panel.View.ModeHost.IsVisible.Should().BeFalse();
            });

            // Exercise UI-bound async toggles and ConfirmRequest on the ThemeHost STA Dispatcher thread.
            await host.On(_ => panel!.ModeVm.Amethyst.LoadAsync());
            panel!.ModeVm.Amethyst.ShowShadowRecordHint.Should().BeTrue();

            await host.On(_ => panel.ModeVm.Amethyst.ToggleDenuvoAliasesCommand.ExecuteAsync(null));
            panel.AmethystService.DenuvoAliases.Should().BeTrue();

            await host.On(_ => panel.ModeVm.Amethyst.ToggleShadowRecordCommand.ExecuteAsync(null));
            panel.AmethystService.Record.Should().BeTrue();
            panel.ModeVm.Amethyst.ShowShadowRecordHint.Should().BeFalse();

            await host.On(_ => panel.ModeVm.Amethyst.ToggleShadowAutoMigrateCommand.ExecuteAsync(null));
            panel.AmethystService.AutoMigrate.Should().BeFalse();

            ConfirmRequest? captured = null;
            panel.PluginVm.Confirm = req => { captured = req; return true; };
            await host.On(_ => panel.PluginVm.InstallCommand.ExecuteAsync(null));
            captured.Should().NotBeNull();
            panel.PluginService.InstallCalls.Should().Be(1);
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
    public void Extensions_header_hides_to_one_line_gives_height_back_and_persists()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var panel = Build();
                panel.Extensions.IsHeaderCollapsed.Should().BeFalse("default: expanded");
                var shown = window = Offscreen(panel.View, 760, 560);
                shown.Show();
                void Pump()
                {
                    shown.UpdateLayout();
                    Flush();
                    shown.UpdateLayout();
                }
                Pump();

                HubHeaderAssert.TogglesAndGivesBackHeight(
                    panel.View, "ModeHost", $"{LuaToolsGui.Resources.Strings.Nav_Extensions} · {LuaToolsGui.Resources.Strings.Nav_Mode}",
                    Pump);

                panel.Extensions.ToggleHeaderCommand.Execute(null);
                panel.Extensions.SelectedTab = ExtensionsTab.Plugin;
                panel.Extensions.CompactHeaderText.Should().Be(
                    $"{LuaToolsGui.Resources.Strings.Nav_Extensions} · {LuaToolsGui.Resources.Strings.Nav_Plugin}");

                var reread = new SettingsService(Path.Combine(_root, "settings"));
                reread.ExtensionsHeaderCollapsed.Should().BeTrue("the choice survives a restart");
                reread.GamesHeaderCollapsed.Should().BeFalse("each hub keeps its own choice");
                new ExtensionsViewModel(settings: reread).IsHeaderCollapsed.Should().BeTrue();
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void Extensions_tab_bar_keeps_high_contrast_foregrounds_and_fork_policy_guards()
    {
        Directory.CreateDirectory(_root);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        string viewsDir = Path.Combine(dir!.FullName, "src", "LuaToolsGui", "Views");

        string extXaml = File.ReadAllText(Path.Combine(viewsDir, "ExtensionsView.xaml"));
        extXaml.Should().Contain("TabBarContainerStyle");
        extXaml.Should().Contain("TabBarItemStyle");

        File.ReadAllText(Path.Combine(viewsDir, "PluginView.xaml")).Should().NotContain("Amethyst");
        AppConfig.GithubReleasesRepos.Should().BeEmpty();

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var panel = Build();
                window = Offscreen(panel.View, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();

                RadioButton[] tabs = [panel.View.TabMode, panel.View.TabPlugin];

                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    window.UpdateLayout();
                    Flush();

                    var primaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextPrimaryBrush")).Color;
                    var secondaryColor = ((SolidColorBrush)Application.Current.TryFindResource("TextSecondaryBrush")).Color;
                    var baseBg = ((SolidColorBrush)Application.Current.TryFindResource("SurfaceBaseBrush")).Color;
                    var accent = ((SolidColorBrush)Application.Current.TryFindResource("AccentBrush")).Color;

                    // Same floors the Settings tab bar meets: text/glyphs AA, the active underline 3:1 (WCAG 1.4.11).
                    Wcag.Contrast(primaryColor, baseBg).Should().BeGreaterThanOrEqualTo(4.5, $"active tab on {palette.Id}");
                    Wcag.Contrast(secondaryColor, baseBg).Should().BeGreaterThanOrEqualTo(4.5, $"inactive tab on {palette.Id}");
                    Wcag.Contrast(accent, baseBg).Should().BeGreaterThanOrEqualTo(3.0, $"tab underline on {palette.Id}");

                    foreach (var tab in tabs)
                    {
                        var expected = tab.IsChecked == true ? primaryColor : secondaryColor;
                        ((SolidColorBrush)tab.Foreground).Color.Should().Be(expected);
                        var label = VisualTreeHelpers.FindDescendant<TextBlock>(tab);
                        label.Should().NotBeNull();
                        ((SolidColorBrush)label!.Foreground).Color.Should().Be(expected);
                        // The glyph too: WPF-UI icons must inherit the tab's brush, never fall back to black.
                        var glyph = VisualTreeHelpers.FindDescendant<Wpf.Ui.Controls.SymbolIcon>(tab);
                        glyph.Should().NotBeNull();
                        ((SolidColorBrush)glyph!.Foreground).Color.Should().Be(expected);
                    }
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public async Task Hidden_tab_stays_offline_and_rapid_tab_switching_coalesces_each_page_load()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Panel? panel = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                panel = Build();
                panel.PluginService.Gate = new TaskCompletionSource();
                panel.AmethystService.Gate = new TaskCompletionSource();
                window = Offscreen(panel.View, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();
            });
            await WaitUntil(() => panel!.AmethystService.StatusCalls == 1);
            await Settle();

            // Opened on Mode: the hidden Plugin tab must not touch the network.
            panel!.PluginService.StatusCalls.Should().Be(0);
            panel.AmethystService.StatusCalls.Should().Be(1);

            // Hammer the tabs while both page loads are still in flight.
            for (int i = 0; i < 4; i++)
            {
                host.On(_ => { panel.Extensions.SelectedTab = ExtensionsTab.Plugin; Flush(); });
                host.On(_ => { panel.Extensions.SelectedTab = ExtensionsTab.Mode; Flush(); });
            }
            await Settle();

            panel.PluginService.StatusCalls.Should().Be(1, "every Plugin show joins the load already in flight");
            panel.AmethystService.StatusCalls.Should().Be(1, "every Mode show joins the load already in flight");

            host.On(_ => { panel.PluginService.Gate!.SetResult(); panel.AmethystService.Gate!.SetResult(); });
            await Settle();

            // Once a load has landed, showing the tab again refreshes (the old per-visit behaviour).
            host.On(_ => { panel.Extensions.SelectedTab = ExtensionsTab.Plugin; Flush(); });
            await WaitUntil(() => panel.PluginService.StatusCalls == 2);
            panel.PluginService.StatusCalls.Should().Be(2);
        }
        finally
        {
            host.On(_ =>
            {
                panel?.PluginService.Gate?.TrySetResult();
                panel?.AmethystService.Gate?.TrySetResult();
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public async Task Opening_straight_on_Plugin_loads_it_and_rehosting_the_singleton_view_is_safe()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Window? second = null;
        Panel? panel = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                panel = Build();
                // Home's "Plugin status" card: the tab is picked BEFORE the page is shown.
                panel.Extensions.SelectedTab = ExtensionsTab.Plugin;
                window = Offscreen(panel.View, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();
            });
            await WaitUntil(() => panel!.PluginService.StatusCalls == 1);
            await Settle();

            panel!.PluginService.StatusCalls.Should().Be(1);
            panel.AmethystService.StatusCalls.Should().Be(0, "the hidden Mode tab stays offline");
            host.On(_ => panel.View.TabPlugin.IsChecked.Should().BeTrue());

            // Navigate away and back, the way NavigationView re-parents a DI singleton page, several times.
            host.On(_ =>
            {
                for (int i = 0; i < 3; i++)
                {
                    window!.Content = null;
                    Flush();
                    second ??= Offscreen(new Border(), 920, 720);
                    second.Content = panel.View;
                    second.Show();
                    second.UpdateLayout();
                    Flush();
                    second.Content = null;
                    Flush();
                    window.Content = panel.View;
                    window.UpdateLayout();
                    Flush();
                }
                panel.View.PluginHost.IsVisible.Should().BeTrue();
                panel.View.ModeHost.IsVisible.Should().BeFalse();
            });
            await Settle();
            panel.AmethystService.StatusCalls.Should().Be(0);
        }
        finally
        {
            host.On(_ =>
            {
                second?.Close();
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public async Task A_stale_page_load_never_overwrites_the_state_an_install_just_refreshed()
    {
        Directory.CreateDirectory(_root);
        Window? window = null;
        Panel? panel = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                panel = Build();
                panel.PluginService.Gate = new TaskCompletionSource();
                panel.Extensions.SelectedTab = ExtensionsTab.Plugin;
                window = Offscreen(panel.View, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();
            });
            // The page load is stuck on a slow status check...
            await WaitUntil(() => panel!.PluginService.StatusCalls == 1);

            // ...while the user installs; the forced refresh afterwards reports the plugin installed.
            panel!.PluginVm.Confirm = _ => true;
            await host.On(_ => panel.PluginVm.InstallCommand.ExecuteAsync(null));
            panel.PluginVm.IsInstalled.Should().BeTrue();

            // The old load finally lands: it must be dropped, not paint "not installed" over the new state.
            host.On(_ => panel.PluginService.Gate!.SetResult());
            await Settle();
            panel.PluginVm.IsInstalled.Should().BeTrue("a refresh older than the latest one is discarded");
        }
        finally
        {
            host.On(_ =>
            {
                panel?.PluginService.Gate?.TrySetResult();
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    /// <summary>Polls on the UI thread until <paramref name="condition"/> holds, failing after 5 s.</summary>
    private async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!host.On(_ => { Flush(); return condition(); }))
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the awaited page load never happened");
            await Task.Delay(10);
        }
    }

    /// <summary>Lets the dispatcher drain queued continuations before asserting that nothing MORE happened.</summary>
    private async Task Settle()
    {
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(20);
            host.On(_ => Flush());
        }
    }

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

}
