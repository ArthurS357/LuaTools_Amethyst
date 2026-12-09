using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.9.0 shell polish: Ctrl+B / Ctrl+K from anywhere (blocked under a modal), and the "update available" dots on
/// Extensions (Mode / Plugin tabs) and About, fed by the status checks the app already makes.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class ShellShortcutsAndUpdateBadgesTests(ThemeHost host) : IDisposable
{
    private static readonly string UpdateSuffix = $" · {LuaToolsGui.Resources.Strings.Plugin_Badge_UpdateAvailable}";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-shell-shortcuts-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    // ── Fakes ───────────────────────────────────────────────────────

    /// <summary>GitHub stand-in: a release whose tag nothing ever installed, or 404 (offline).</summary>
    private sealed class ReleaseHandler : HttpMessageHandler
    {
        public bool Online { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Online
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"tag_name\":\"v-test-never-installed\",\"assets\":[]}", Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>The real status check, with the files reported present.</summary>
    private sealed class InstalledAmethyst(SteamService steam, GithubProxy gh, DownloadNotice notice,
        InstallManifestService manifests, PluginRemovalService removal, UnlockerService unlocker)
        : AmethystToolService(steam, gh, notice, manifests, removal, unlocker)
    {
        public override bool IsInstalledLocally() => true;
    }

    /// <summary>Out of date until installed; reports like the real check does.</summary>
    private sealed class UpdatableAmethyst(SteamService steam, GithubProxy gh, DownloadNotice notice,
        InstallManifestService manifests, PluginRemovalService removal, UnlockerService unlocker)
        : AmethystToolService(steam, gh, notice, manifests, removal, unlocker)
    {
        private bool _updated;

        public override bool IsInstalledLocally() => true;
        public override bool IsActive => true;
        public override bool CanUninstall => true;
        public override string? LastBackupDirectory => null;
        public override bool? ReadDenuvoAliases() => false;
        public override (bool Record, bool AutoMigrate)? ReadShadowSettings() => (false, true);

        public override Task<AmethystToolStatus> GetStatusAsync(bool force = false, CancellationToken ct = default)
        {
            var st = new AmethystToolStatus(true, _updated ? "v2" : "v1", "v2", UpdateAvailable: !_updated, Offline: false);
            ReportUpdateAvailability(st.UpdateAvailable);
            return Task.FromResult(st);
        }

        public override Task<(bool ok, string? error)> InstallAsync(IProgress<double?>? progress, CancellationToken ct = default)
        {
            _updated = true;
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    /// <summary>Plugin out of date until installed; reports like the real check does.</summary>
    private sealed class UpdatablePlugin(SteamService steam, GithubProxy gh, CacheService cache, SettingsService settings,
        DownloadNotice notice)
        : PluginInstallerService(steam, gh, null!, cache, settings, notice, null!, null!, NullLogger<PluginInstallerService>.Instance)
    {
        private bool _updated;

        public override Task<PluginStatus> GetStatusAsync(bool force = false, CancellationToken ct = default)
        {
            var st = new PluginStatus(
                FrontendInstalled: true, DllInstalled: true, DllMatches: _updated, InstalledTag: _updated ? "v2" : "v1",
                LatestTag: "v2", UpdateAvailable: !_updated, MillenniumPresent: false, Offline: false,
                Port8080Busy: false, ActiveSource: AppConfig.DefaultPluginSource.Slug, Sources: []);
            ReportUpdateAvailability(st.UpdateAvailable);
            return Task.FromResult(st);
        }

        public override Task<(bool ok, string? error)> InstallAsync(IProgress<double?>? progress, CancellationToken ct = default)
        {
            _updated = true;
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    /// <summary>A page with a search box, standing in for Add / Manage under their real page types.</summary>
    private sealed class SearchPage : UserControl, ISearchFocusable
    {
        public TextBox Box { get; } = new() { Text = "last query" };
        public Grid Scrim { get; } = new() { Visibility = Visibility.Collapsed };
        public int FocusCalls { get; private set; }

        public SearchPage()
        {
            Scrim.Background = (Brush)Application.Current.FindResource("ScrimBrush");
            var grid = new Grid();
            grid.Children.Add(Box);
            grid.Children.Add(Scrim);
            Content = grid;
        }

        public void FocusSearch()
        {
            FocusCalls++;
            ISearchFocusable.Focus(Box);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private sealed class RefreshablePage : UserControl, IRefreshableView
    {
        public bool CanRefresh { get; set; } = true;
        public int RefreshCount { get; private set; }
        public Grid Scrim { get; } = new() { Visibility = Visibility.Collapsed };

        public RefreshablePage()
        {
            Scrim.Background = (Brush)Application.Current.FindResource("ScrimBrush");
            var grid = new Grid();
            grid.Children.Add(Scrim);
            Content = grid;
        }

        public bool TryRefresh()
        {
            if (!CanRefresh) return false;
            RefreshCount++;
            return true;
        }
    }

    private sealed class Pages(Func<Type, object?>? resolveOverride = null) : IServiceProvider
    {
        public UserControl Home { get; } = new();
        public SearchPage Games { get; } = new();
        public SearchPage Add { get; } = new();
        public UserControl Downloads { get; } = new();
        public SearchPage Manage { get; } = new();
        public SearchPage Builds { get; } = new();
        public SearchPage Fixes { get; } = new();
        public UserControl Extensions { get; } = new();
        public UserControl About { get; } = new();
        public UserControl Settings { get; } = new();

        public object? GetService(Type serviceType) =>
            resolveOverride?.Invoke(serviceType) ?? (
            serviceType == typeof(HomeView) ? Home
            : serviceType == typeof(GamesHubView) ? Games
            : serviceType == typeof(DownloadView) ? Add
            : serviceType == typeof(DownloadsView) ? Downloads
            : serviceType == typeof(ManageView) ? Manage
            : serviceType == typeof(BuildsView) ? Builds
            : serviceType == typeof(FixesView) ? Fixes
            : serviceType == typeof(ExtensionsView) ? Extensions
            : serviceType == typeof(AboutView) ? About
            : serviceType == typeof(SettingsView) ? Settings
            : null);
    }

    private sealed record Services(
        SettingsService Settings, SteamService Steam, CacheService Cache, GithubProxy Gh, DownloadNotice Notice,
        InstallManifestService Manifests, PluginRemovalService Removal, UnlockerService Unlocker, AuthService Auth);

    private Services Build(HttpMessageHandler handler)
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot, MinimizeToTray = true };
        var steam = new SteamService(settings);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var gh = new GithubProxy(handler);
        var notice = new DownloadNotice();
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice, manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var auth = new AuthService(handler, Path.Combine(_root, "auth.dat"));
        return new Services(settings, steam, cache, gh, notice, manifests, removal, unlocker, auth);
    }

    // ── Update dots ─────────────────────────────────────────────────

    [Fact]
    public async Task AmethystTool_status_check_publishes_its_update_and_offline_never_claims_one()
    {
        Directory.CreateDirectory(_root);
        var handler = new ReleaseHandler();
        var s = Build(handler);
        var amethyst = new InstalledAmethyst(s.Steam, s.Gh, s.Notice, s.Manifests, s.Removal, s.Unlocker);
        var seen = new List<bool>();
        amethyst.UpdateAvailabilityChanged += seen.Add;

        handler.Online = true;
        (await amethyst.GetStatusAsync(force: true)).UpdateAvailable.Should().BeTrue();

        handler.Online = false;
        var offline = await amethyst.GetStatusAsync(force: true);
        offline.Offline.Should().BeTrue();
        offline.UpdateAvailable.Should().BeFalse();

        seen.Should().Equal([true, false], "offline is 'could not check', never 'update available'");
    }

    [Fact]
    public async Task Dots_follow_the_services_from_any_thread_and_the_nav_labels_say_it()
    {
        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        var amethyst = new UpdatableAmethyst(s.Steam, s.Gh, s.Notice, s.Manifests, s.Removal, s.Unlocker);
        var plugin = new UpdatablePlugin(s.Steam, s.Gh, s.Cache, s.Settings, s.Notice);
        var updates = new UpdateService(s.Settings); // no AppUpdateRepos: self-update off, no request
        ExtensionsViewModel? ext = null;
        MainViewModel? main = null;
        var raised = new List<string?>();

        host.On(_ =>
        {
            ext = new ExtensionsViewModel(amethyst, plugin);
            main = new MainViewModel(s.Auth, s.Steam, null!, s.Settings, ext, updates);
            main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            updates.Sources.IsDisabled.Should().BeTrue();
            main.HasAppUpdate.Should().BeFalse("self-update off never shows the About dot");
            ext.HasAnyUpdate.Should().BeFalse();
            main.ExtensionsNavLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Extensions);
            ext.ModeTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Mode);
        });

        // The Steam-open flow finishes its checks on the thread pool.
        await Task.Run(() => amethyst.ReportUpdateAvailability(true));
        host.On(_ =>
        {
            Flush();
            ext!.HasModeUpdate.Should().BeTrue();
            ext.HasAnyUpdate.Should().BeTrue();
            ext.ModeTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Mode + UpdateSuffix);
            ext.PluginTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Plugin);
            main!.ExtensionsNavLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Extensions + UpdateSuffix);
            raised.Should().Contain(nameof(MainViewModel.ExtensionsNavLabel));

            plugin.ReportUpdateAvailability(true);
            amethyst.ReportUpdateAvailability(false);
            Flush();
            ext.HasPluginUpdate.Should().BeTrue();
            ext.HasAnyUpdate.Should().BeTrue("the plugin still has one");
            ext.PluginTabLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Plugin + UpdateSuffix);

            plugin.ReportUpdateAvailability(false);
            Flush();
            ext.HasAnyUpdate.Should().BeFalse();
            main.ExtensionsNavLabel.Should().Be(LuaToolsGui.Resources.Strings.Nav_Extensions);

            // UpdateService raises UpdateReady only once a GUI update is downloaded and staged.
            var ready = (Action?)typeof(UpdateService)
                .GetField(nameof(UpdateService.UpdateReady), BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(updates);
            ready.Should().NotBeNull("MainViewModel listens for the staged GUI update");
            ready!();
            Flush();
            main.HasAppUpdate.Should().BeTrue();
            main.AboutNavLabel.Should().Be(LuaToolsGui.Resources.Strings.About_Nav + UpdateSuffix);
        });
    }

    [Fact]
    public async Task A_successful_update_clears_the_Mode_and_Plugin_dots()
    {
        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        var amethyst = new UpdatableAmethyst(s.Steam, s.Gh, s.Notice, s.Manifests, s.Removal, s.Unlocker);
        var plugin = new UpdatablePlugin(s.Steam, s.Gh, s.Cache, s.Settings, s.Notice);
        var toast = new ToastService();
        ExtensionsViewModel? ext = null;
        AmethystToolViewModel? amethystVm = null;
        PluginViewModel? pluginVm = null;
        host.On(_ =>
        {
            ext = new ExtensionsViewModel(amethyst, plugin);
            amethystVm = new AmethystToolViewModel(amethyst, toast);
            pluginVm = new PluginViewModel(plugin, toast) { Confirm = _ => true };
        });

        await host.On(_ => amethystVm!.LoadAsync());
        await host.On(_ => pluginVm!.LoadAsync());
        host.On(_ => { Flush(); ext!.HasModeUpdate.Should().BeTrue(); ext.HasPluginUpdate.Should().BeTrue(); });

        await host.On(_ => amethystVm!.InstallConfirmedAsync());
        await host.On(_ => pluginVm!.InstallCommand.ExecuteAsync(null));
        host.On(_ =>
        {
            Flush();
            ext!.HasModeUpdate.Should().BeFalse("the refresh after the AmethystTool update clears its dot");
            ext.HasPluginUpdate.Should().BeFalse("the refresh after the plugin update clears its dot");
            ext.HasAnyUpdate.Should().BeFalse();
        });
    }

    [Fact]
    public async Task An_unattended_plugin_auto_update_clears_the_dot_without_a_page_refresh()
    {
        // The Steam-open flow and /check-updates install through AutoUpdateAsync and never re-read status.
        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        s.Settings.PluginAutoUpdate = true;
        var plugin = new UpdatablePlugin(s.Steam, s.Gh, s.Cache, s.Settings, s.Notice);
        ExtensionsViewModel? ext = null;
        host.On(_ => ext = new ExtensionsViewModel(null, plugin));

        (await Task.Run(() => plugin.AutoUpdateAsync())).Should().BeTrue();

        host.On(_ =>
        {
            Flush();
            ext!.HasPluginUpdate.Should().BeFalse("a successful unattended update leaves nothing to update");
        });
    }

    // ── Shortcuts ───────────────────────────────────────────────────

    [Fact]
    public void Every_page_with_a_search_box_exposes_it_to_Ctrl_K()
    {
        typeof(ISearchFocusable).IsAssignableFrom(typeof(GamesHubView)).Should().BeTrue("GamesHubView forwards Ctrl+K to the active sub-panel");
        foreach (var page in new[] { typeof(DownloadView), typeof(ManageView), typeof(BuildsView), typeof(FixesView) })
        {
            typeof(ISearchFocusable).IsAssignableFrom(page).Should().BeTrue($"{page.Name} has a search box");
            page.GetField("SearchBox", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType
                .Should().BeAssignableTo<TextBox>();
        }
        foreach (var page in new[] { typeof(HomeView), typeof(DownloadsView), typeof(ExtensionsView), typeof(AboutView), typeof(SettingsView) })
            typeof(ISearchFocusable).IsAssignableFrom(page).Should().BeFalse($"{page.Name} has no search: Ctrl+K goes to Add");
    }

    [Fact]
    public void Ctrl_B_and_Ctrl_K_run_from_any_page_and_stop_under_a_modal()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var vm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var pages = new Pages();
                window = new MainWindow(vm, pages, s.Settings, s.Steam)
                {
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(HomeView));

                // Anything but exactly Ctrl+B / Ctrl+K passes through, untouched and unhandled.
                window.HandleShellShortcut(Key.B, ModifierKeys.Control | ModifierKeys.Shift).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.None).Should().BeFalse();
                foreach (var editing in new[] { Key.C, Key.V, Key.A, Key.X, Key.Z })
                    window.HandleShellShortcut(editing, ModifierKeys.Control).Should().BeFalse($"Ctrl+{editing} is the text box's");
                vm.IsSidebarCollapsed.Should().BeFalse();

                // Ctrl+B toggles and persists, both ways.
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeTrue();
                vm.IsSidebarCollapsed.Should().BeTrue();
                s.Settings.SidebarCollapsed.Should().BeTrue();
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeTrue();
                vm.IsSidebarCollapsed.Should().BeFalse();
                s.Settings.SidebarCollapsed.Should().BeFalse();

                // Ctrl+K on a page without search: go to Games (Add tab), then focus its box once it has loaded.
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(GamesHubView));
                vm.Games.SelectedTab.Should().Be(GamesTab.Add);
                pages.Games.FocusCalls.Should().Be(1);
                pages.Games.Box.IsFocused.Should().BeTrue("Ctrl+K lands in Add's search box");
                pages.Games.Box.SelectedText.Should().Be("last query", "typing replaces the last query");

                // Ctrl+K on a page with search: focus it there, no navigation.
                window.NavigateToBuilds();
                Pump(window);
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(BuildsView));
                pages.Builds.FocusCalls.Should().Be(1);
                pages.Games.FocusCalls.Should().Be(1);
                pages.Builds.Box.IsFocused.Should().BeTrue();

                // A page confirmation overlay is up: both shortcuts stay off, nothing changes.
                pages.Builds.Scrim.Visibility = Visibility.Visible;
                Pump(window);
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse();
                vm.IsSidebarCollapsed.Should().BeFalse();
                pages.Builds.FocusCalls.Should().Be(1);

                pages.Builds.Scrim.Visibility = Visibility.Collapsed;
                Pump(window);
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeTrue();
                vm.IsSidebarCollapsed.Should().BeTrue();

                // The first-run overlay covers the whole shell: blocked too.
                onboarding.IsOpen = true;
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse();
                vm.IsSidebarCollapsed.Should().BeTrue();
                onboarding.IsOpen = false;
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                CloseForReal(window);
            });
        }
    }

    [Fact]
    public void An_overlay_counts_only_while_it_is_on_screen()
    {
        host.On(app =>
        {
            var scrim = app.FindResource("ScrimBrush");
            var overlay = new Grid { Background = (Brush)scrim };
            var page = new Border { Child = new Grid { Children = { overlay } } };
            var window = new Window
            {
                Width = 300,
                Height = 200,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Content = page,
            };
            try
            {
                window.Show();
                Pump(window);
                MainWindow.HasOpenOverlay(page, scrim).Should().BeTrue();

                overlay.Visibility = Visibility.Collapsed;
                Pump(window);
                MainWindow.HasOpenOverlay(page, scrim).Should().BeFalse();

                // The Manage / Fixes detail flyouts cover the page with the softer scrim.
                var soft = app.FindResource("ScrimSoftBrush");
                overlay.Visibility = Visibility.Visible;
                overlay.Background = (Brush)soft;
                Pump(window);
                MainWindow.HasOpenOverlay(page, scrim, soft).Should().BeTrue();

                overlay.Background = Brushes.Transparent; // a non-scrim layer is not a modal
                Pump(window);
                MainWindow.HasOpenOverlay(page, scrim, soft).Should().BeFalse();
                MainWindow.HasOpenOverlay(null, scrim).Should().BeFalse();
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Ctrl_1_to_6_and_Ctrl_comma_navigate_all_pages_respect_guards_and_ignore_repeat_or_extra_modifiers()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var vm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var pages = new Pages();
                window = new MainWindow(vm, pages, s.Settings, s.Steam)
                {
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                Type[] expectedOrder =
                [
                    typeof(HomeView),
                    typeof(GamesHubView),
                    typeof(BuildsView),
                    typeof(FixesView),
                    typeof(ExtensionsView),
                    typeof(AboutView),
                ];

                // Top-row D1..D6 (starting from Settings so 1 -> HomeView actually switches page)
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(SettingsView));

                for (int i = 0; i < expectedOrder.Length; i++)
                {
                    Key dKey = Key.D1 + i;
                    window.HandleShellShortcut(dKey, ModifierKeys.Control).Should().BeTrue($"Ctrl+{i + 1}");
                    Pump(window);
                    window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(expectedOrder[i]);
                }

                // NumPad1..NumPad6 + Ctrl+, from non-Home page
                for (int i = expectedOrder.Length - 1; i >= 0; i--)
                {
                    Key numKey = Key.NumPad1 + i;
                    window.HandleShellShortcut(numKey, ModifierKeys.Control).Should().BeTrue($"Ctrl+NumPad{i + 1}");
                    Pump(window);
                    window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(expectedOrder[i]);
                }

                // Removed sidebar positions 7 and 8 are no longer mapped.
                window.HandleShellShortcut(Key.D7, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.D8, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.NumPad7, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.NumPad8, ModifierKeys.Control).Should().BeFalse();

                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(SettingsView));

                // Modifier guards (AltGr, Ctrl+Shift, None, Alt) and repeat guard
                foreach (var badMods in new[]
                         {
                             ModifierKeys.Control | ModifierKeys.Alt,
                             ModifierKeys.Control | ModifierKeys.Shift,
                             ModifierKeys.None,
                             ModifierKeys.Alt,
                         })
                {
                    window.HandleShellShortcut(Key.D2, badMods).Should().BeFalse();
                    window.HandleShellShortcut(Key.NumPad2, badMods).Should().BeFalse();
                    window.HandleShellShortcut(Key.OemComma, badMods).Should().BeFalse();
                }

                window.HandlePreviewKeyDown(Key.D2, ModifierKeys.Control, isRepeat: true).Should().BeFalse();
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(SettingsView));

                // Blocked by page modal scrim
                window.HandleShellShortcut(Key.D2, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                pages.Games.Scrim.Visibility = Visibility.Visible;
                Pump(window);
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeFalse();
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(GamesHubView));
                pages.Games.Scrim.Visibility = Visibility.Collapsed;
                Pump(window);

                // Blocked by onboarding overlay
                onboarding.IsOpen = true;
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeFalse();
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(GamesHubView));
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                CloseForReal(window);
            });
        }
    }

    [Fact]
    public async Task Esc_clears_focused_nonempty_search_in_search_views_after_overlays_and_flyouts()
    {
        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        var appList = new SteamAppListCache(Path.Combine(_root, "applist.json"), new ReleaseHandler());
        var appInfo = new SteamAppInfoCache(s.Cache, new ReleaseHandler(), Path.Combine(_root, "details"));
        var covers = new CoverCache(new ReleaseHandler());
        var toast = new ToastService();
        var queue = host.On(_ => new DownloadQueue(s.Cache));
        var depotInfo = new SteamDepotInfo(new ReleaseHandler());
        var notice = new InsecureTransportNotice(s.Settings, toast);
        var api = new LuaToolsApiClient(s.Auth, appInfo, covers, notice, s.Settings);
        var hubcap = new HubcapService(new ReleaseHandler(), TimeSpan.FromSeconds(5));
        var vault = new LuaVault(() => s.Steam.StPlugInDir, Path.Combine(_root, "vault"));
        var installer = new LuaInstaller(s.Steam, s.Settings, s.Cache, vault);
        var depotTool = new DepotDownloaderService(s.Gh, s.Steam, s.Auth, s.Cache, api, installer);
        var library = new SteamLibraryService(s.Steam);
        var cleanup = new GameCleanupService(() => s.Steam.StPlugInDir, () => s.Steam.DepotCacheDir, library, vault, s.Cache, () => s.Settings.ManifestBackupFolder, () => null, () => false);
        using var backups = new LuaToolsGui.Services.Backups.ManifestBackupService(s.Settings, s.Steam, installer, appList, toast);
        var jobs = new ManifestJobFactory(api, hubcap, s.Settings, installer, s.Cache, covers, depotTool, toast, backups);
        var hardware = new HardwareAppIdService(s.Gh, s.Cache);
        var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);
        var steamless = new SteamlessService(s.Gh, library, depotInfo);
        var launcher = new SteamGameLauncher(s.Steam, library);
        var downloadVm = new DownloadViewModel(api, hubcap, s.Settings, s.Auth, toast, installer, appList, appInfo, covers, depotInfo, hardware, drop, s.Cache, queue, jobs);
        var manageVm = new ManageViewModel(s.Steam, appList, appInfo, covers, toast, s.Settings, steamless, launcher, library, vault, cleanup);
        var buildsVm = new BuildsViewModel(s.Steam, vault, appList, appInfo, covers, depotInfo, depotTool, toast, s.Settings, queue, jobs, cleanup);
        var fixesVm = new FixesViewModel(api, s.Auth, installer, s.Steam, library, covers, toast, s.Settings, new DenuvoFixService(), queue);

        var originalMotion = Motion.AnimationsEnabledProvider;
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                // 1. DownloadView: overlay/results priority -> focused Escape clears -> unfocused/empty ignored
                var addView = new DownloadView(downloadVm);
                window = MakeWindow(addView);
                window.Show();
                Pump(window);

                downloadVm.SearchText = "portal";
                downloadVm.IsConfirmingOverwrite = true;
                addView.SearchBox.Focus();
                RaiseEscape(addView).Should().BeTrue();
                downloadVm.IsConfirmingOverwrite.Should().BeFalse();
                downloadVm.SearchText.Should().Be("portal");

                // The drop-install ConfirmOverlay is a modal too: Esc cancels it, never the search behind it.
                // Staged like DropInstallTests: batch open + overlay up (the real path needs SteamAppListCache).
                var dropFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var tallyField = typeof(DropInstallViewModel).GetField("_tally", dropFlags)!;
                tallyField.SetValue(drop, Activator.CreateInstance(tallyField.FieldType));
                typeof(DropInstallViewModel).GetField("_queue", dropFlags)!.SetValue(drop, new Queue<string>());
                drop.IsConfirming = true;
                RaiseEscape(addView).Should().BeTrue();
                drop.IsConfirming.Should().BeFalse("Escape cancels the drop confirmation");
                downloadVm.SearchText.Should().Be("portal", "the search behind the drop confirmation stays put");

                downloadVm.IsResultsOpen = true;
                RaiseEscape(addView).Should().BeTrue();
                downloadVm.IsResultsOpen.Should().BeFalse();
                downloadVm.SearchText.Should().Be("portal");

                RaiseEscape(addView).Should().BeTrue();
                downloadVm.SearchText.Should().BeEmpty();
                RaiseEscape(addView).Should().BeFalse("empty search box leaves Escape unhandled");

                downloadVm.SearchText = "portal";
                var otherFocus = new Button { Content = "Other", Focusable = true };
                ((Grid)addView.Content).Children.Add(otherFocus);
                window.UpdateLayout();
                otherFocus.Focus();
                RaiseEscape(addView).Should().BeFalse("unfocused search box must not clear");
                downloadVm.SearchText.Should().Be("portal");
                window.Close();
                window = null;

                // 2. ManageView: IsDetailOpen priority -> IsRemoving guard -> focused Escape clears
                var manageView = new ManageView(manageVm);
                window = MakeWindow(manageView);
                window.Show();
                Pump(window);

                manageVm.SearchText = "portal";
                var tile = new LuaTileViewModel(400, "400.lua", DateTime.UtcNow, "Portal", false);
                manageVm.SelectedTile = tile;
                manageView.SearchBox.Focus();
                manageVm.IsRemoving = true;
                RaiseEscape(manageView).Should().BeFalse();
                manageVm.IsDetailOpen.Should().BeTrue();
                manageVm.SearchText.Should().Be("portal");

                manageVm.IsRemoving = false;
                RaiseEscape(manageView).Should().BeTrue();
                manageVm.IsDetailOpen.Should().BeFalse();
                manageVm.SearchText.Should().Be("portal");

                RaiseEscape(manageView).Should().BeTrue();
                manageVm.SearchText.Should().BeEmpty();
                window.Close();
                window = null;

                // 3. BuildsView: IsShowingDetail priority -> focused Escape clears
                var buildsView = new BuildsView(buildsVm);
                window = MakeWindow(buildsView);
                window.Show();
                Pump(window);

                buildsVm.SearchText = "portal";
                buildsVm.ActiveGame = tile;
                buildsView.SearchBox.Focus();
                RaiseEscape(buildsView).Should().BeTrue();
                buildsVm.IsShowingDetail.Should().BeFalse();
                buildsVm.SearchText.Should().Be("portal");

                buildsView.SearchBox.Focus();
                RaiseEscape(buildsView).Should().BeTrue();
                buildsVm.SearchText.Should().BeEmpty();
                window.Close();
                window = null;

                // 4. FixesView: IsConfirmingRevert -> IsDetailOpen -> focused Escape clears
                var fixesView = new FixesView(fixesVm);
                window = MakeWindow(fixesView);
                window.Show();
                Pump(window);

                fixesVm.SearchText = "portal";
                fixesVm.IsConfirmingRevert = true;
                fixesView.SearchBox.Focus();
                RaiseEscape(fixesView).Should().BeTrue();
                fixesVm.IsConfirmingRevert.Should().BeFalse();
                fixesVm.SearchText.Should().Be("portal");

                RaiseEscape(fixesView).Should().BeTrue();
                fixesVm.SearchText.Should().BeEmpty();
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
                manageVm.CancelBackgroundPrefetch();
                fixesVm.CancelLoad();
            });
            await queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task MakeFixOverlay_blocks_Ctrl_K_and_Ctrl_1_in_MainWindow_and_Esc_closes_first()
    {
        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        var appInfo = new SteamAppInfoCache(s.Cache, new ReleaseHandler(), Path.Combine(_root, "details"));
        var covers = new CoverCache(new ReleaseHandler());
        var toast = new ToastService();
        var queue = host.On(_ => new DownloadQueue(s.Cache));
        var notice = new InsecureTransportNotice(s.Settings, toast);
        var api = new LuaToolsApiClient(s.Auth, appInfo, covers, notice, s.Settings);
        var vault = new LuaVault(() => s.Steam.StPlugInDir, Path.Combine(_root, "vault"));
        var installer = new LuaInstaller(s.Steam, s.Settings, s.Cache, vault);
        var library = new SteamLibraryService(s.Steam);
        var fixesVm = new FixesViewModel(api, s.Auth, installer, s.Steam, library, covers, toast, s.Settings, new DenuvoFixService(), queue);

        var originalMotion = Motion.AnimationsEnabledProvider;
        MainWindow? window = null;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var fixesView = new FixesView(fixesVm);
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, toast);
                var vm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var pages = new Pages(t => t == typeof(FixesView) ? fixesView : null);
                window = new MainWindow(vm, pages, s.Settings, s.Steam)
                {
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                window.HandleShellShortcut(Key.D4, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(FixesView));

                fixesVm.SearchText = "elden";
                fixesView.SearchBox.Focus();
                fixesVm.OpenMakeFixGuideCommand.Execute(null);
                Pump(window);

                fixesVm.IsMakeFixOpen.Should().BeTrue();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse("MakeFixOverlay blocks Ctrl+K");
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse("MakeFixOverlay blocks Ctrl+1");
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeFalse("MakeFixOverlay blocks Ctrl+,");
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(FixesView));

                RaiseEscape(fixesView).Should().BeTrue();
                Pump(window);
                fixesVm.IsMakeFixOpen.Should().BeFalse();
                fixesVm.SearchText.Should().Be("elden", "closing MakeFixOverlay must not wipe the search box");

                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeTrue("closing unblocks shell navigation");
                Pump(window);
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(HomeView));
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                fixesVm.CancelLoad();
                CloseForReal(window);
            });
            await queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Refreshable_views_wire_F5_and_Ctrl_R_respect_CanExecute_and_block_under_modals()
    {
        foreach (var page in new[] { typeof(HomeView), typeof(GamesHubView), typeof(ManageView), typeof(BuildsView), typeof(FixesView), typeof(DownloadsView), typeof(ExtensionsView) })
            typeof(IRefreshableView).IsAssignableFrom(page).Should().BeTrue($"{page.Name} supports keyboard refresh");
        foreach (var page in new[] { typeof(DownloadView), typeof(AboutView), typeof(SettingsView) })
            typeof(IRefreshableView).IsAssignableFrom(page).Should().BeFalse($"{page.Name} has no page-level refresh");

        Directory.CreateDirectory(_root);
        var s = Build(new ReleaseHandler());
        var appList = new SteamAppListCache(Path.Combine(_root, "applist.json"), new ReleaseHandler());
        var appInfo = new SteamAppInfoCache(s.Cache, new ReleaseHandler(), Path.Combine(_root, "details"));
        var covers = new CoverCache(new ReleaseHandler());
        var toast = new ToastService();
        var queue = host.On(_ => new DownloadQueue(s.Cache));
        var depotInfo = new SteamDepotInfo(new ReleaseHandler());
        var notice = new InsecureTransportNotice(s.Settings, toast);
        var api = new LuaToolsApiClient(s.Auth, appInfo, covers, notice, s.Settings);
        var hubcap = new HubcapService(new ReleaseHandler(), TimeSpan.FromSeconds(5));
        var vault = new LuaVault(() => s.Steam.StPlugInDir, Path.Combine(_root, "vault"));
        var installer = new LuaInstaller(s.Steam, s.Settings, s.Cache, vault);
        var depotTool = new DepotDownloaderService(s.Gh, s.Steam, s.Auth, s.Cache, api, installer);
        var library = new SteamLibraryService(s.Steam);
        var cleanup = new GameCleanupService(() => s.Steam.StPlugInDir, () => s.Steam.DepotCacheDir, library, vault, s.Cache, () => s.Settings.ManifestBackupFolder, () => null, () => false);
        using var backups = new LuaToolsGui.Services.Backups.ManifestBackupService(s.Settings, s.Steam, installer, appList, toast);
        var jobs = new ManifestJobFactory(api, hubcap, s.Settings, installer, s.Cache, covers, depotTool, toast, backups);
        var steamless = new SteamlessService(s.Gh, library, depotInfo);
        var launcher = new SteamGameLauncher(s.Steam, library);
        var amethyst = new AmethystToolService(s.Steam, s.Gh, new DownloadNotice(), s.Manifests, s.Removal, s.Unlocker);
        var plugin = new UpdatablePlugin(s.Steam, s.Gh, s.Cache, s.Settings, new DownloadNotice());
        var updates = new UpdateService(s.Settings);
        var drop = new DropInstallViewModel(installer, appList, appInfo, depotInfo);

        var homeVm = new HomeViewModel(s.Steam, s.Auth, appList, appInfo, covers, drop, s.Unlocker, plugin, amethyst, updates, toast, queue, backups);
        var manageVm = new ManageViewModel(s.Steam, appList, appInfo, covers, toast, s.Settings, steamless, launcher, library, vault, cleanup);
        var buildsVm = new BuildsViewModel(s.Steam, vault, appList, appInfo, covers, depotInfo, depotTool, toast, s.Settings, queue, jobs, cleanup, library);
        var fixesVm = new FixesViewModel(api, s.Auth, installer, s.Steam, library, covers, toast, s.Settings, new DenuvoFixService(), queue);
        var downloadsVm = new DownloadsViewModel(queue, toast, covers);

        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                // Real ViewModel CanExecute guards
                manageVm.RefreshCommand.CanExecute(null).Should().BeTrue();
                manageVm.IsBusy = true;
                manageVm.RefreshCommand.CanExecute(null).Should().BeFalse();
                manageVm.IsBusy = false;
                manageVm.IsRemoving = true;
                manageVm.RefreshCommand.CanExecute(null).Should().BeFalse();
                manageVm.IsRemoving = false;

                buildsVm.RefreshCommand.CanExecute(null).Should().BeTrue();
                buildsVm.IsRemoving = true;
                buildsVm.RefreshCommand.CanExecute(null).Should().BeFalse();
                buildsVm.IsRemoving = false;

                fixesVm.RefreshCommand.CanExecute(null).Should().BeTrue();
                fixesVm.IsBusy = true;
                fixesVm.RefreshCommand.CanExecute(null).Should().BeFalse();
                fixesVm.IsBusy = false;
                fixesVm.IsLoadingFixes = true;
                fixesVm.RefreshCommand.CanExecute(null).Should().BeFalse();
                fixesVm.IsLoadingFixes = false;

                downloadsVm.RefreshCommand.CanExecute(null).Should().BeTrue();
                homeVm.RefreshStatusCommand.CanExecute(null).Should().BeTrue();

                // Clear filters refilters once, however many filters it resets.
                manageVm.SelectedType = "Game";
                manageVm.SelectedGenre = "Action";
                int refilters = 0;
                void Count(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
                {
                    if (e.PropertyName == nameof(ManageViewModel.FilterCountText)) refilters++;
                }
                manageVm.PropertyChanged += Count;
                manageVm.ClearFiltersCommand.Execute(null);
                manageVm.PropertyChanged -= Count;
                refilters.Should().Be(1);
                manageVm.HasActiveFilters.Should().BeFalse();

                // Ctrl+K on a game's build page goes to the depot search, not the hidden grid search.
                var buildsView = new BuildsView(buildsVm);
                var buildsWindow = new Window
                {
                    Content = buildsView,
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                buildsWindow.Show();
                Pump(buildsWindow);
                // No dispatcher pump past this point: the page's own load would clear a game that is not on disk.
                buildsVm.ActiveGame = new LuaTileViewModel(400, "400.lua", DateTime.UnixEpoch, "Portal", nameIsPlaceholder: false);
                buildsWindow.UpdateLayout();
                buildsView.FocusSearch();
                var depotSearch = buildsView.DetailPane.DepotSearchBox;
                depotSearch.IsFocused.Should().BeTrue();

                // Esc there clears the query and stays on the game; the page is only left once it is empty.
                depotSearch.Text = "windows";
                depotSearch.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(depotSearch)!, 0, Key.Escape)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent,
                });
                depotSearch.Text.Should().BeEmpty();
                buildsVm.ActiveGame.Should().NotBeNull();
                buildsVm.ActiveGame = null;
                buildsWindow.Close();

                // Manage toolbar: beside the search when wide, under it when narrow, and nothing past the edge.
                foreach (var (width, row) in new[] { (524.0, 1), (900.0, 0) })
                {
                    var manageView = new ManageView(manageVm) { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
                    var layoutWindow = new Window
                    {
                        Content = manageView,
                        Width = 1080,
                        Height = 720,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -20000,
                        Top = -20000,
                        ShowActivated = false,
                        ShowInTaskbar = false,
                    };
                    layoutWindow.Show();
                    layoutWindow.UpdateLayout();
                    layoutWindow.UpdateLayout();
                    var toolbar = Descendants(manageView).OfType<WrapPanel>()
                        .First(w => w.Style == (Style)manageView.FindResource("SettingsRowActionsStyle"));
                    Grid.GetRow(toolbar).Should().Be(row, $"at {width} px");
                    var controls = Descendants(toolbar.Parent).OfType<Control>()
                        .Where(c => c is Button or ComboBox or TextBox && c.IsVisible && c.ActualWidth > 0).ToList();
                    controls.Should().NotBeEmpty();
                    foreach (var control in controls)
                        control.TranslatePoint(new Point(control.ActualWidth, 0), manageView).X
                            .Should().BeLessThanOrEqualTo(width + 0.5, $"{control.GetType().Name} at {width} px");
                    layoutWindow.Close();
                }

                // Real DownloadsView wired through IRefreshableView
                var downloadsView = new DownloadsView(downloadsVm);
                downloadsView.TryRefresh().Should().BeTrue();

                // Shell F5 / Ctrl+R routing with CanExecute, repeat, extra modifier, and modal guards
                var homeStub = new RefreshablePage();
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, toast);
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var pages = new Pages(t => t == typeof(HomeView) ? homeStub : null);
                window = new MainWindow(mainVm, pages, s.Settings, s.Steam)
                {
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeTrue();
                homeStub.RefreshCount.Should().Be(1);

                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeTrue();
                homeStub.RefreshCount.Should().Be(2);

                // Repeat and extra modifiers ignored
                window.HandlePreviewKeyDown(Key.F5, ModifierKeys.None, isRepeat: true).Should().BeFalse();
                window.HandlePreviewKeyDown(Key.R, ModifierKeys.Control, isRepeat: true).Should().BeFalse();
                window.HandleShellShortcut(Key.F5, ModifierKeys.Shift).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control | ModifierKeys.Shift).Should().BeFalse();
                homeStub.RefreshCount.Should().Be(2);

                // CanExecute == false skips refresh without marking handled
                homeStub.CanRefresh = false;
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeFalse();
                homeStub.RefreshCount.Should().Be(2);
                homeStub.CanRefresh = true;

                // Blocked by page modal scrim, shortcuts modal, and onboarding
                homeStub.Scrim.Visibility = Visibility.Visible;
                Pump(window);
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeFalse();
                homeStub.Scrim.Visibility = Visibility.Collapsed;
                Pump(window);

                mainVm.OpenKeyboardShortcutsCommand.Execute(null);
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeFalse();
                mainVm.CloseKeyboardShortcutsCommand.Execute(null);

                onboarding.IsOpen = true;
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeFalse();
                homeStub.RefreshCount.Should().Be(2);
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                homeVm.Dispose();
                downloadsVm.Dispose();
                manageVm.CancelBackgroundPrefetch();
                fixesVm.CancelLoad();
                CloseForReal(window);
            });
            await queue.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(760, 560, true)]
    [InlineData(1080, 560, false)]
    public void KeyboardShortcutsOverlay_F1_and_titlebar_button_open_cycle_tab_block_background_and_restore_focus(
        int width, int height, bool startCollapsed)
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var compiledOverlay = CompiledBaml.LoadView("Views/KeyboardShortcutsOverlay.xaml");
                compiledOverlay.Measure(new Size(width, height));
                compiledOverlay.Arrange(new Rect(0, 0, width, height));
                compiledOverlay.DesiredSize.Height.Should().BeGreaterThan(0);

                var s = Build(new ReleaseHandler());
                s.Settings.SidebarCollapsed = startCollapsed;
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var pages = new Pages();
                window = new MainWindow(mainVm, pages, s.Settings, s.Steam)
                {
                    Width = width,
                    Height = height,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                // Discrete TitleBar button visible, accessible, and clickable at min height in both sidebar states.
                window.ShortcutsHelpButton.IsVisible.Should().BeTrue();
                window.ShortcutsHelpButton.IsEnabled.Should().BeTrue();
                System.Windows.Automation.AutomationProperties.GetName(window.ShortcutsHelpButton)
                    .Should().Be(LuaToolsGui.Resources.Strings.Shortcuts_OpenTooltip);

                // Real DWM hit-test: the window's WM_NCHITTEST hooks (WPF-UI TitleBar + WindowChrome) must
                // report the button as client area, or a real mouse click would start a window drag instead.
                // The empty middle of the title bar is the control: it must still be the caption.
                var button = window.ShortcutsHelpButton;
                NcHitTest(window, button, new Point(button.ActualWidth / 2, button.ActualHeight / 2))
                    .Should().Be(HtClient, "the TitleBar shortcuts button must receive real mouse clicks");
                var titleBar = (Wpf.Ui.Controls.TitleBar)window.ShellRoot.Children[0];
                NcHitTest(window, titleBar, new Point(titleBar.ActualWidth / 2, titleBar.ActualHeight / 2))
                    .Should().Be(HtCaption, "the rest of the title bar must still drag the window");

                // Navigate to Games (Manage tab) so we can verify search text & focus behavior behind the modal.
                window.NavigateToManage();
                Pump(window);
                mainVm.Games.SelectedTab.Should().Be(GamesTab.Manage);
                pages.Games.Box.Focus();
                Pump(window);

                // F1 opens the modal, moves focus inside it, traps Tab with Cycle, and fits the viewport.
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeTrue();
                Pump(window);
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue();
                window.ShortcutsOverlay.Visibility.Should().Be(Visibility.Visible);
                window.ShortcutsOverlay.Dialog.ActualHeight.Should().BeLessThanOrEqualTo(height);
                KeyboardNavigation.GetTabNavigation(window.ShortcutsOverlay.Dialog)
                    .Should().Be(KeyboardNavigationMode.Cycle);
                KeyboardNavigation.GetDirectionalNavigation(window.ShortcutsOverlay.Dialog)
                    .Should().Be(KeyboardNavigationMode.Cycle, "arrow keys must not walk focus to the page behind the scrim");
                window.ShortcutsOverlay.CloseShortcutsButton.IsKeyboardFocusWithin
                    .Should().BeTrue("opening the modal must move focus onto its Close action");

                // All background shortcuts are blocked while the modal is open.
                window.HandleShellShortcut(Key.D1, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.OemComma, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.F5, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.R, ModifierKeys.Control).Should().BeFalse();
                window.RootNavigation.SelectedItem!.TargetPageType.Should().Be(typeof(GamesHubView));

                // Esc closes the modal and restores focus to the prior control without clearing search.
                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                Pump(window);
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();
                window.ShortcutsOverlay.Visibility.Should().Be(Visibility.Collapsed);
                pages.Games.Box.IsKeyboardFocusWithin.Should().BeTrue("closing via Esc restores prior focus");
                pages.Games.Box.Text.Should().Be("last query");

                // TitleBar button opens, second F1 closes and restores focus to the button.
                window.ShortcutsHelpButton.Focus();
                window.ShortcutsHelpButton.Command!.Execute(null);
                Pump(window);
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue();

                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeTrue();
                Pump(window);
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();
                window.ShortcutsHelpButton.IsKeyboardFocusWithin.Should().BeTrue();

                // Backdrop click closes cleanly.
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeTrue();
                Pump(window);
                window.ShortcutsOverlay.Backdrop.RaiseEvent(
                    new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    {
                        RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                    });
                Pump(window);
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();

                // Blocked when another modal/flyout or onboarding is already open.
                pages.Games.Scrim.Visibility = Visibility.Visible;
                Pump(window);
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse();
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();
                pages.Games.Scrim.Visibility = Visibility.Collapsed;
                Pump(window);

                onboarding.IsOpen = true;
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse();
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                CloseForReal(window);
            });
        }
    }

    /// <summary>
    /// 1.10.0: the TitleBar shortcuts button shares the caption buttons' centre line and keeps a gap before Minimize,
    /// in Normal AND Maximized (measured before the fix: 9.5 px lower and touching Minimize in both states).
    /// </summary>
    // Maximizing has no non-activating form (SW_MAXIMIZE): this window briefly covers the primary monitor.
    // The trait lets a headless/CI run filter it out (--filter Category!=Desktop).
    [Fact]
    [Trait("Category", "Desktop")]
    public void ShortcutsHelpButton_aligns_with_the_caption_buttons_keeps_a_gap_and_hit_tests_in_normal_and_maximized()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        try
        {
            host.On(_ =>
            {
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                window = new MainWindow(mainVm, new Pages(), s.Settings, s.Steam)
                {
                    Width = 1080,
                    Height = 720,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                var button = window.ShortcutsHelpButton;
                var titleBar = (Wpf.Ui.Controls.TitleBar)window.ShellRoot.Children[0];
                button.Margin.Right.Should().BeGreaterThan(0, "the button must not touch Minimize");

                foreach (var state in new[] { WindowState.Normal, WindowState.Maximized })
                {
                    window.WindowState = state;
                    Pump(window);

                    var minimize = FindNamed(titleBar, "PART_MinimizeButton")
                        ?? throw new InvalidOperationException("WPF-UI TitleBar has no PART_MinimizeButton");
                    Rect buttonBox = button.TransformToAncestor(titleBar).TransformBounds(new Rect(button.RenderSize));
                    Rect minimizeBox = minimize.TransformToAncestor(titleBar).TransformBounds(new Rect(minimize.RenderSize));

                    (buttonBox.Top + buttonBox.Height / 2).Should().BeApproximately(minimizeBox.Top + minimizeBox.Height / 2, 1,
                        $"the shortcuts button shares the caption buttons' centre line ({state})");
                    (minimizeBox.Left - buttonBox.Right).Should().BeGreaterThanOrEqualTo(8, $"a visible gap before Minimize ({state})");
                    buttonBox.Height.Should().BeGreaterThanOrEqualTo(24, "still a comfortable click target");

                    NcHitTest(window, button, new Point(button.ActualWidth / 2, button.ActualHeight / 2))
                        .Should().Be(HtClient, $"the button receives real mouse clicks ({state})");
                    NcHitTest(window, titleBar, new Point(titleBar.ActualWidth / 2, titleBar.ActualHeight / 2))
                        .Should().Be(HtCaption, $"the empty title bar still drags the window ({state})");
                }

                window.WindowState = WindowState.Normal;
                Pump(window);
            });
        }
        finally
        {
            host.On(_ => CloseForReal(window));
        }
    }

    /// <summary>1.11.0: the Activity Center is a shell modal. While it is open the navigation shortcuts are
    /// blocked, Esc closes it (before the shortcuts guide) and the title bar carries its button.</summary>
    [Fact]
    public void ActivityCenter_blocks_shortcuts_while_open_and_Esc_closes_it()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        try
        {
            host.On(_ =>
            {
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                window = new MainWindow(mainVm, new Pages(), s.Settings, s.Steam)
                {
                    Width = 760,
                    Height = 560,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                window.ActivityCenterButton.Command.Should().BeSameAs(mainVm.Activity.OpenCommand);
                window.ActivityOverlay.Visibility.Should().Be(Visibility.Collapsed);

                mainVm.Activity.IsOpen = true;
                Pump(window);
                window.ActivityOverlay.Visibility.Should().Be(Visibility.Visible);
                window.HandleShellShortcut(Key.D3, ModifierKeys.Control).Should().BeFalse("a modal is up");
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse("the guide never opens over it");

                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                mainVm.Activity.IsOpen.Should().BeFalse();
                Pump(window);
                window.ActivityOverlay.Visibility.Should().Be(Visibility.Collapsed);
                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeFalse("nothing left to close");
            });
        }
        finally
        {
            host.On(_ => CloseForReal(window));
        }
    }

    /// <summary>1.11.0: Ctrl+P opens the palette (focus in its search box), blocks the other shortcuts, toggles
    /// with Ctrl+P, closes on Esc, never opens over another modal, and the arrows/Enter drive the list.</summary>
    [Fact]
    public void CtrlP_palette_opens_focuses_search_runs_with_Enter_and_closes_on_Esc()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        try
        {
            host.On(_ =>
            {
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                var ran = new List<string>();
                mainVm.Palette.Commands = () =>
                [
                    new PaletteEntry("Alpha", "Page", () => ran.Add("alpha")),
                    new PaletteEntry("Beta", "Page", () => ran.Add("beta")),
                ];
                window = new MainWindow(mainVm, new Pages(), s.Settings, s.Steam)
                {
                    Width = 760,
                    Height = 560,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeTrue();
                Pump(window);
                mainVm.Palette.IsOpen.Should().BeTrue();
                window.PaletteOverlay.Visibility.Should().Be(Visibility.Visible);
                window.PaletteOverlay.PaletteSearchBox.IsKeyboardFocusWithin.Should().BeTrue("typing goes straight to the search");
                window.HandleShellShortcut(Key.D3, ModifierKeys.Control).Should().BeFalse("a modal is up");

                PressKey(window.PaletteOverlay.PaletteSearchBox, Key.Down);
                mainVm.Palette.Selected!.Title.Should().Be("Beta");
                PressKey(window.PaletteOverlay.PaletteSearchBox, Key.Enter);
                ran.Should().Equal("beta");
                mainVm.Palette.IsOpen.Should().BeFalse();

                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeTrue();
                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeTrue("Ctrl+P again closes it");
                mainVm.Palette.IsOpen.Should().BeFalse();

                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeTrue();
                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                mainVm.Palette.IsOpen.Should().BeFalse();

                mainVm.Activity.IsOpen = true;
                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeFalse("never over another modal");
                mainVm.Palette.IsOpen.Should().BeFalse();
                mainVm.Activity.IsOpen = false;
            });
        }
        finally
        {
            host.On(_ => CloseForReal(window));
        }

        static void PressKey(UIElement source, Key key) =>
            source.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });
    }

    /// <summary>1.11.0 H2: modal priority prevents stacking Activity over Shortcuts and closing Shortcuts behind Activity/Palette.</summary>
    [Fact]
    public void Shell_modal_priority_blocks_activity_over_shortcuts_and_F1_behind_top_modals()
    {
        Directory.CreateDirectory(_root);
        MainWindow? window = null;
        try
        {
            host.On(_ =>
            {
                var s = Build(new ReleaseHandler());
                var onboarding = new OnboardingViewModel(s.Auth, s.Cache, s.Settings, null!, s.Steam, null!, new ToastService());
                var mainVm = new MainViewModel(s.Auth, s.Steam, onboarding, s.Settings);
                window = new MainWindow(mainVm, new Pages(), s.Settings, s.Steam)
                {
                    Width = 760,
                    Height = 560,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                Pump(window);

                mainVm.OpenKeyboardShortcutsCommand.Execute(null);
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue();

                mainVm.Activity.OpenCommand.Execute(null);
                mainVm.Activity.IsOpen.Should().BeFalse("Activity Center must not stack over the open F1 shortcuts guide");

                mainVm.Activity.IsOpen = true;
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse("F1 must not close shortcuts behind Activity Center");
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue();
                mainVm.Activity.IsOpen = false;

                mainVm.Palette.IsOpen = true;
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse("F1 must not close shortcuts behind Palette");
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue();

                mainVm.Onboarding.IsOpen = true;
                window.HandleShellShortcut(Key.P, ModifierKeys.Control).Should().BeFalse("Ctrl+P must not close Palette while Onboarding is above it");
                mainVm.Palette.IsOpen.Should().BeTrue();
                mainVm.Onboarding.IsOpen = false;
                mainVm.Palette.IsOpen = false;
                mainVm.CloseKeyboardShortcutsCommand.Execute(null);
            });
        }
        finally
        {
            host.On(_ => CloseForReal(window));
        }
    }

    /// <summary>1.11.0: the F1 guide lists Ctrl+P, localized, in the compiled BAML.</summary>
    [Fact]
    public void KeyboardShortcutsOverlay_lists_the_CtrlP_palette()
    {
        string xaml = File.ReadAllText(Path.Combine(Ui111.RepoRoot(), "src", "LuaToolsGui", "Views", "KeyboardShortcutsOverlay.xaml"));
        xaml.Should().Contain("Text=\"Ctrl+P\"").And.Contain("Strings.Shortcuts_Palette");
        host.On(_ =>
        {
            var overlay = CompiledBaml.LoadView("Views/KeyboardShortcutsOverlay.xaml");
            overlay.FindName("PaletteShortcutRow").Should().NotBeNull();
        });
    }

    /// <summary>1.10.0: the F1 guide lists Ctrl+V (paste files on Add), localized, in the compiled BAML.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pt-BR")]
    public void KeyboardShortcutsOverlay_lists_the_localized_CtrlV_paste_shortcut(string culture)
    {
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            host.On(_ =>
            {
                System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(culture);
                var overlay = CompiledBaml.LoadView("Views/KeyboardShortcutsOverlay.xaml");
                var window = new Window
                {
                    Width = 760,
                    Height = 560,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Content = overlay,
                };
                try
                {
                    window.Show();
                    Pump(window);
                    var row = FindNamed(overlay, "PasteShortcutRow")
                        ?? throw new InvalidOperationException("PasteShortcutRow missing from the F1 guide");
                    var texts = new List<string>();
                    void Collect(DependencyObject d)
                    {
                        if (d is TextBlock tb) texts.Add(tb.Text);
                        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Collect(VisualTreeHelper.GetChild(d, i));
                    }
                    Collect(row);
                    texts.Should().Contain("Ctrl+V");
                    texts.Should().Contain(LuaToolsGui.Resources.Strings.Shortcuts_Desc_Paste);
                    LuaToolsGui.Resources.Strings.Shortcuts_Desc_Paste.Should().NotBeNullOrWhiteSpace()
                        .And.NotContain("PENDING_TRANSLATION");
                    if (culture == "pt-BR")
                        LuaToolsGui.Resources.Strings.Shortcuts_Desc_Paste.Should().Contain("Adicionar", "pt-BR is translated, not English");
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            host.On(_ => System.Globalization.CultureInfo.CurrentUICulture = original);
            System.Globalization.CultureInfo.CurrentUICulture = original;
        }
    }

    private static FrameworkElement? FindNamed(DependencyObject root, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name) return fe;
            if (FindNamed(child, name) is { } hit) return hit;
        }
        return null;
    }

    private const int WmNcHitTest = 0x0084;
    private const nint HtClient = 1;
    private const nint HtCaption = 2;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

    /// <summary>Send a real WM_NCHITTEST for <paramref name="local"/> inside <paramref name="element"/>.</summary>
    private static nint NcHitTest(Window window, FrameworkElement element, Point local)
    {
        Point screen = element.PointToScreen(local);
        int x = (int)Math.Round(screen.X), y = (int)Math.Round(screen.Y);
        nint lParam = (nint)((y << 16) | (x & 0xFFFF));
        return SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, WmNcHitTest, 0, lParam);
    }

    private static Window MakeWindow(UIElement content) => new()
    {
        Width = 960,
        Height = 700,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
        Content = content,
    };

    private static bool RaiseEscape(UIElement target)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(args);
        return args.Handled;
    }

    // ── Helpers ─────────────────────────────────────────────────────

    private static void Pump(Window window)
    {
        for (int i = 0; i < 5; i++)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
        }
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

    /// <summary>Same teardown as SidebarCollapseTests: the real close path ends in Application.Shutdown(), which
    /// would take ThemeHost down for every later test.</summary>
    private static void CloseForReal(MainWindow? window)
    {
        if (window is null) return;
        if (typeof(MainWindow).GetField("_tray", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(window) is IDisposable tray)
            tray.Dispose();
        if (Delegate.CreateDelegate(typeof(System.ComponentModel.CancelEventHandler), window,
                "OnWindowClosing", ignoreCase: false, throwOnBindFailure: false)
            is System.ComponentModel.CancelEventHandler closeToTray)
            window.Closing -= closeToTray;
        window.Close();
    }
}
