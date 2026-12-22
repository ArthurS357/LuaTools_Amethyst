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
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

[Collection(ThemeHostCollection.Name)]
public sealed class AmethystHealthScanTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-health-scan-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class StubPageProvider : IServiceProvider
    {
        public UserControl Home { get; } = new();
        public UserControl Games { get; } = new();
        public UserControl Manage { get; } = new();

        public object? GetService(Type serviceType) =>
            serviceType == typeof(HomeView) ? Home
            : serviceType == typeof(GamesHubView) ? Games
            : serviceType == typeof(ManageView) ? Manage
            : null;
    }

    private sealed record Harness(
        string SteamDir,
        string StateDir,
        string ToolsDir,
        SettingsService Settings,
        SteamService Steam,
        InstallManifestService Manifests,
        AmethystToolService Amethyst,
        AmethystHealthScanService Scanner,
        ToastService Toast);

    private Harness CreateHealthyHarness(DateTimeOffset? fixedNow = null)
    {
        string steamDir = Path.Combine(_root, "Steam");
        string stateDir = Path.Combine(_root, "AppState");
        string toolsDir = Path.Combine(_root, "AmethystState", "tools");
        string logsDir = Path.Combine(steamDir, "amethysttool");
        Directory.CreateDirectory(Path.Combine(steamDir, "config", "stplug-in"));
        Directory.CreateDirectory(stateDir);
        Directory.CreateDirectory(toolsDir);
        Directory.CreateDirectory(logsDir);

        File.WriteAllBytes(Path.Combine(steamDir, "steam.exe"), Encoding.UTF8.GetBytes("STEAM_EXE_V1"));
        File.WriteAllBytes(Path.Combine(steamDir, "steamclient64.dll"), Encoding.UTF8.GetBytes("STEAM_CLIENT64_V1"));

        foreach (string payload in AmethystToolPlan.PayloadFiles)
        {
            string path = Path.Combine(steamDir, payload);
            if (payload.Equals(AmethystToolConfig.FileName, StringComparison.OrdinalIgnoreCase))
                File.WriteAllText(path, "[compatibility]\ndenuvo_aliases = false\n", new UTF8Encoding(false));
            else
                File.WriteAllBytes(path, Encoding.UTF8.GetBytes($"PAYLOAD_{payload}_V1"));
        }

        foreach (string tool in AmethystToolPlan.ToolFiles)
            File.WriteAllBytes(Path.Combine(toolsDir, tool), Encoding.UTF8.GetBytes($"TOOL_{tool}_V1"));

        // Realistic healthy AmethystTool spdlog output including known benign warnings.
        File.WriteAllText(Path.Combine(logsDir, "main.log"), """
            [2026-12-06 15:19:41.867] [info] [tid=29000] [Log.cpp:87 Log::Init()] Log initialised at D:\steam\amethysttool
            [2026-12-06 15:19:41.867] [info] [tid=29000] [dllmain.cpp:108 InitThread()] AmethystTool init thread started
            [2026-12-06 15:19:43.971] [warning] [tid=29000] [RemoteToml.cpp:145 RemoteToml::FetchOnMiss()] RemoteToml(pattern/steamclient): mirror failed (http://127.0.0.1:9/pattern/steamclient/abc.toml ok=false HTTP=0)
            [2026-12-06 15:19:43.972] [warning] [tid=29000] [RemoteToml.cpp:202 RemoteToml::FetchOnMiss()] RemoteToml(pattern/steamclient): no source available
            [2026-12-06 15:19:50.238] [info] [tid=29844] [PatternLoader.cpp:547 RunAutoMigration()] PatternLoader: steamclient auto-migrated 21 of 21 function(s) in 6264 ms
            [2026-12-06 15:19:50.386] [info] [tid=29000] [dllmain.cpp:235 InitThread()] AmethystTool init complete
            """);
        File.WriteAllText(Path.Combine(logsDir, "platform.log"),
            "[2026-12-06 15:19:43.971] [warning] [tid=29000] [Http.cpp:169 Execute()] http://127.0.0.1:9/pattern/steamclient/abc.toml - WinHttpSendRequest failed (error=12029)\n");
        File.WriteAllText(Path.Combine(logsDir, "misc.log"),
            "[2026-12-06 15:19:54.117] [warning] [tid=29336] [Hooks_Misc.cpp:122 Hooks_Misc::GetAppIDForCurrentPipeWrap()] GetAppIDForCurrentPipeWrap called before capture — returning 0\n");
        File.WriteAllText(Path.Combine(logsDir, "ipc.log"),
            "[2026-12-06 15:19:50.280] [warning] [tid=29000] [Hooks_IPC.cpp:182 Hooks_IPC::RegisterHandlers()] [Handler Disabled] no IPC spec for IClientUGC::SubscribeItem pre=no post=yes\n");

        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamDir };
        var steam = new SteamService(settings);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var gh = new GithubProxy(new NotFoundHandler());
        var notice = new DownloadNotice();
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice, manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var amethyst = new AmethystToolService(steam, gh, notice, manifests, removal, unlocker)
        {
            StateDirectoryOverride = Path.Combine(_root, "AmethystState"),
        };
        var scanner = new AmethystHealthScanService(
            steam, amethyst, manifests, stateDir, toolsDir,
            fixedNow is { } dt ? () => dt : null);

        return new Harness(steamDir, stateDir, toolsDir, settings, steam, manifests, amethyst, scanner, new ToastService());
    }

    // ── 1. Healthy baseline & zero false positives ──────────────────────────

    [Fact]
    public async Task First_healthy_scan_writes_local_baseline_and_ignores_benign_engine_warnings()
    {
        var h = CreateHealthyHarness(new DateTimeOffset(2026, 12, 6, 18, 0, 0, TimeSpan.Zero));

        var first = await h.Scanner.ScanAsync();

        first.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        first.IsBaselineFirstRun.Should().BeTrue();
        first.SteamUpdated.Should().BeFalse();
        first.SteamCheck.State.Should().Be(HealthCheckState.Healthy);
        first.EngineCheck.State.Should().Be(HealthCheckState.Healthy);
        first.LogsCheck.State.Should().Be(HealthCheckState.Healthy);
        first.CanReinstallEngine.Should().BeFalse();
        first.CanAcceptSteamBaseline.Should().BeFalse();
        File.Exists(h.Scanner.BaselineFilePath).Should().BeTrue();
        Directory.GetFiles(h.StateDir, "*.tmp").Should().BeEmpty();

        var second = await h.Scanner.ScanAsync();

        second.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        second.IsBaselineFirstRun.Should().BeFalse("baseline was already recorded by the first healthy scan");
        second.SteamUpdated.Should().BeFalse();
    }

    // ── 2. Steam update detection & baseline revalidation ───────────────────

    [Theory]
    [InlineData("steamclient64.dll")]
    [InlineData("steam.exe")]
    public async Task Changed_steam_binary_triggers_SteamUpdated_and_can_be_confirmed_as_new_baseline(string binaryName)
    {
        var h = CreateHealthyHarness();
        (await h.Scanner.ScanAsync()).OverallStatus.Should().Be(HealthOverallStatus.Healthy);

        File.WriteAllBytes(Path.Combine(h.SteamDir, binaryName), Encoding.UTF8.GetBytes($"UPDATED_{binaryName}_V2"));

        var afterUpdate = await h.Scanner.ScanAsync();

        afterUpdate.OverallStatus.Should().Be(HealthOverallStatus.SteamUpdated);
        afterUpdate.SteamUpdated.Should().BeTrue();
        afterUpdate.SteamCheck.State.Should().Be(HealthCheckState.Warning);
        afterUpdate.PreviousSteamVersion.Should().NotBeNullOrWhiteSpace();
        afterUpdate.CurrentSteamVersion.Should().NotBeNullOrWhiteSpace();
        afterUpdate.PreviousSteamVersion.Should().NotBe(afterUpdate.CurrentSteamVersion);
        afterUpdate.CanAcceptSteamBaseline.Should().BeTrue();
        afterUpdate.CanReinstallEngine.Should().BeFalse();

        (await h.Scanner.AcceptCurrentSteamBaselineAsync()).Should().BeTrue();

        // Locked against reading: the scan that follows an accept reuses its fingerprints instead of rehashing.
        using var locked = new FileStream(
            Path.Combine(h.SteamDir, "steam.exe"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var revalidated = await h.Scanner.ScanAsync();
        revalidated.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        revalidated.SteamUpdated.Should().BeFalse();

        // Only that one: the next scan reads the (still locked) file again and cannot vouch for it.
        (await h.Scanner.ScanAsync()).OverallStatus.Should().NotBe(HealthOverallStatus.Healthy);
    }

    // ── 3. Missing/corrupt engine files & log/sandbox failure detection ─────

    [Fact]
    public async Task Missing_tool_or_corrupt_engine_payload_is_reported_critical_without_recording_broken_baseline()
    {
        var h = CreateHealthyHarness();
        File.Delete(Path.Combine(h.ToolsDir, "pattern_migrate.exe"));
        File.WriteAllBytes(Path.Combine(h.SteamDir, "AmethystTool.dll"), []);

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Critical);
        report.EngineCheck.State.Should().Be(HealthCheckState.Critical);
        report.EngineCheck.Summary.Should().Contain("AmethystTool.dll").And.Contain("pattern_migrate.exe");
        report.CanReinstallEngine.Should().BeTrue();
        report.IsBaselineFirstRun.Should().BeFalse();
        File.Exists(h.Scanner.BaselineFilePath).Should().BeFalse("a broken state must never be saved as the healthy baseline");
    }

    [Fact]
    public async Task Corrupted_toml_or_manifest_hash_mismatch_flags_engine_critical()
    {
        var h = CreateHealthyHarness();
        string dllPath = Path.Combine(h.SteamDir, "AmethystTool.dll");
        h.Manifests.RecordExclusive(new InstalledPlugin(
            PluginIds.AmethystTool, "v1.8.4", DateTimeOffset.UtcNow,
            [new InstalledFile("AmethystTool.dll", AssetIntegrity.Sha256OfFile(dllPath))]));

        // Simulate corrupted/replaced DLL and invalid UTF-8 in amethysttool.toml
        File.WriteAllBytes(dllPath, Encoding.UTF8.GetBytes("TAMPERED_DLL_BYTES"));
        File.WriteAllBytes(Path.Combine(h.SteamDir, AmethystToolConfig.FileName), [0xFF, 0xFE, 0x00]);

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Critical);
        report.EngineCheck.State.Should().Be(HealthCheckState.Critical);
        report.EngineCheck.Summary.Should().Contain("AmethystTool.dll").And.Contain(AmethystToolConfig.FileName);
    }

    [Fact]
    public async Task Recent_session_hook_errors_and_lua_sandbox_blocks_are_detected_while_old_sessions_are_ignored()
    {
        var h = CreateHealthyHarness();
        string mainLog = Path.Combine(h.SteamDir, "amethysttool", "main.log");

        // Old failed session BEFORE a newer clean Log::Init() must NOT cause a false positive.
        File.WriteAllText(mainLog, """
            [2026-12-01 10:00:00.000] [info] [tid=1] [Log.cpp:87 Log::Init()] Log initialised at D:\steam\amethysttool
            [2026-12-01 10:00:01.000] [error] [tid=1] [PatternLoader.cpp:710] PatternLoader: failed to resolve GetAppByID
            [2026-12-06 15:19:41.867] [info] [tid=29000] [Log.cpp:87 Log::Init()] Log initialised at D:\steam\amethysttool
            [2026-12-06 15:19:50.386] [info] [tid=29000] [dllmain.cpp:235 InitThread()] AmethystTool init complete
            """);

        (await h.Scanner.ScanAsync()).LogsCheck.State.Should().Be(HealthCheckState.Healthy);

        // Latest session records a hook failure and a Lua sandbox violation (with user profile path that must be sanitized).
        string profilePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        File.AppendAllText(mainLog, $"""
            [2026-12-06 18:05:00.100] [error] [tid=42] [PatternLoader.cpp:712] PatternLoader: failed to resolve signature GetAppByID in {profilePath}\steamclient64.dll
            [2026-12-06 18:05:01.200] [warning] [tid=42] [LuaHost.cpp:95] Lua sandbox blocked attempt to index a nil value (global 'os')
            """);

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Critical);
        report.LogsCheck.State.Should().Be(HealthCheckState.Critical);
        report.CanReinstallEngine.Should().BeTrue();
        report.LogsCheck.Detail.Should().NotBeNullOrWhiteSpace();
        if (!string.IsNullOrWhiteSpace(profilePath) && profilePath.Length > 3)
            report.LogsCheck.Detail.Should().NotContain(profilePath);
    }

    [Fact]
    public async Task Scan_reads_binaries_and_logs_with_shared_access_while_open()
    {
        var h = CreateHealthyHarness();
        string dllPath = Path.Combine(h.SteamDir, "steamclient64.dll");
        string logPath = Path.Combine(h.SteamDir, "amethysttool", "main.log");

        using var dllLock = new FileStream(dllPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        using var logLock = new FileStream(logPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
    }

    [Fact]
    public async Task A_log_the_engine_is_still_writing_is_read_and_can_be_rotated()
    {
        var h = CreateHealthyHarness();
        string logPath = Path.Combine(h.SteamDir, "amethysttool", "main.log");

        // spdlog keeps the file open for writing and shares only reading with everyone else.
        using var writer = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete);
        writer.Write("[2026-12-06 18:05:00.100] [error] [tid=42] [PatternLoader.cpp:712] PatternLoader: failed to resolve signature GetAppByID\n"u8);
        writer.Flush();

        (await h.Scanner.ScanAsync()).LogsCheck.State.Should().Be(HealthCheckState.Critical);
    }

    // ── 4. Pop-up policy, ViewModel & real WPF UI ───────────────────────────

    [Theory]
    [InlineData(HealthScanTrigger.Manual, HealthOverallStatus.Healthy, false, true)]
    [InlineData(HealthScanTrigger.Manual, HealthOverallStatus.Healthy, true, true)]
    [InlineData(HealthScanTrigger.Manual, HealthOverallStatus.SteamUpdated, false, true)]
    [InlineData(HealthScanTrigger.Manual, HealthOverallStatus.Critical, false, true)]
    [InlineData(HealthScanTrigger.Startup, HealthOverallStatus.Healthy, false, false)]
    [InlineData(HealthScanTrigger.Startup, HealthOverallStatus.Healthy, true, true)]
    [InlineData(HealthScanTrigger.Startup, HealthOverallStatus.SteamUpdated, false, true)]
    [InlineData(HealthScanTrigger.Startup, HealthOverallStatus.Attention, false, true)]
    [InlineData(HealthScanTrigger.Startup, HealthOverallStatus.Critical, false, true)]
    public void Popup_policy_matches_manual_and_startup_visibility_rules(
        HealthScanTrigger trigger, HealthOverallStatus status, bool showWhenHealthy, bool expected)
    {
        HealthScanPopupPolicy.ShouldShowPopup(trigger, status, showWhenHealthy).Should().Be(expected);
    }

    [Fact]
    public async Task ViewModel_coordinates_startup_manual_preference_and_baseline_acceptance()
    {
        var h = CreateHealthyHarness();
        var vm = new HealthScanViewModel(h.Scanner, h.Settings, h.Toast);

        // Startup + Healthy + pref off => quiet (pop-up stays closed).
        await vm.RunStartupScanAsync();
        vm.LastReport.Should().NotBeNull();
        vm.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        vm.IsOverlayOpen.Should().BeFalse();

        // Startup + Healthy + pref on => opens automatically, and preference persists.
        vm.ShowPopupWhenHealthyOnStartup = true;
        h.Settings.HealthScanShowPopupWhenHealthy.Should().BeTrue();
        await vm.RunStartupScanAsync();
        vm.IsOverlayOpen.Should().BeTrue();
        vm.CloseOverlayCommand.Execute(null);
        vm.IsOverlayOpen.Should().BeFalse();

        // Manual scan ALWAYS opens even when Healthy and pref is off.
        vm.ShowPopupWhenHealthyOnStartup = false;
        await vm.RunManualScanCommand.ExecuteAsync(null);
        vm.IsOverlayOpen.Should().BeTrue();
        vm.CloseOverlayCommand.Execute(null);

        // Startup + SteamUpdated => blocked if onboarding/modal open, otherwise opens automatically.
        File.WriteAllBytes(Path.Combine(h.SteamDir, "steamclient64.dll"), Encoding.UTF8.GetBytes("VALVE_UPDATE"));
        await vm.RunStartupScanAsync(isBlockedByModal: () => true);
        vm.IsOverlayOpen.Should().BeFalse("must not pop up over onboarding or another modal");

        await vm.RunStartupScanAsync(isBlockedByModal: () => false);
        vm.OverallStatus.Should().Be(HealthOverallStatus.SteamUpdated);
        vm.IsOverlayOpen.Should().BeTrue();
        vm.CanAcceptSteamBaseline.Should().BeTrue();

        // Confirming current Steam build updates baseline and refreshes pop-up back to Healthy.
        await vm.AcceptSteamBaselineCommand.ExecuteAsync(null);
        vm.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        vm.CanAcceptSteamBaseline.Should().BeFalse();
    }

    [Theory]
    [InlineData(560, 720)]
    [InlineData(760, 560)]
    [InlineData(1068, 720)]
    public void Health_overlay_and_settings_section_render_from_compiled_BAML_without_clipping(int width, int height)
    {
        var h = CreateHealthyHarness();
        File.WriteAllBytes(Path.Combine(h.SteamDir, "steamclient64.dll"), Encoding.UTF8.GetBytes("BEFORE_CHANGE"));
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;

                var compiledOverlay = CompiledBaml.LoadView("Views/HealthScanOverlay.xaml");
                compiledOverlay.Measure(new Size(width, height));
                compiledOverlay.Arrange(new Rect(0, 0, width, height));
                compiledOverlay.DesiredSize.Width.Should().BeLessThanOrEqualTo(width);

                var compiledSection = CompiledBaml.LoadView("Views/SettingsHealthScanSection.xaml");
                compiledSection.Measure(new Size(width, height));
                compiledSection.Arrange(new Rect(0, 0, width, height));
                compiledSection.DesiredSize.Width.Should().BeLessThanOrEqualTo(width);

                var vm = new HealthScanViewModel(h.Scanner, h.Settings, h.Toast);
                var overlay = new HealthScanOverlay { DataContext = vm };
                window = Offscreen(overlay, width, height);
                window.Show();
                Pump();

                // Populate with a SteamUpdated report so all action buttons are visible and measured.
                vm.LastReport = new AmethystHealthReport(
                    HealthOverallStatus.SteamUpdated,
                    DateTimeOffset.Now,
                    IsBaselineFirstRun: false,
                    SteamUpdated: true,
                    PreviousSteamVersion: "10.0.1",
                    CurrentSteamVersion: "10.0.2",
                    SteamCheck: new HealthCheckItem("steam", HealthCheckState.Warning, "Steam", "Updated", "detail"),
                    EngineCheck: new HealthCheckItem("engine", HealthCheckState.Healthy, "Engine", "OK"),
                    LogsCheck: new HealthCheckItem("logs", HealthCheckState.Healthy, "Logs", "OK"),
                    CanReinstallEngine: false,
                    CanAcceptSteamBaseline: true);
                Pump();

                foreach (var btn in VisualAll(overlay.Dialog).OfType<Wpf.Ui.Controls.Button>().Where(b => b.IsVisible))
                {
                    btn.TranslatePoint(new Point(btn.ActualWidth, 0), overlay.Dialog).X
                        .Should().BeLessThanOrEqualTo(overlay.Dialog.ActualWidth + 1, $"{btn.Content} must not clip at {width} px");
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                window?.Close();
            });
        }
    }

    [Fact]
    public void MainWindow_blocks_shortcuts_under_HealthScanOverlay_and_Esc_restores_focus()
    {
        var h = CreateHealthyHarness();
        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var auth = new AuthService(new NotFoundHandler(), Path.Combine(_root, "auth.dat"));
                var cache = new CacheService(Path.Combine(_root, "cache2"));
                var onboarding = new OnboardingViewModel(auth, cache, h.Settings, null!, h.Steam, null!, h.Toast);
                var healthVm = new HealthScanViewModel(h.Scanner, h.Settings, h.Toast);
                var mainVm = new MainViewModel(auth, h.Steam, onboarding, h.Settings, healthScan: healthVm);
                var pages = new StubPageProvider();
                window = new MainWindow(mainVm, pages, h.Settings, h.Steam)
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
                Pump();

                window.ShortcutsHelpButton.Focus();
                Pump();

                healthVm.IsOverlayOpen = true;
                Pump();

                window.HealthOverlay.Visibility.Should().Be(Visibility.Visible);
                window.HealthOverlay.CloseHealthOverlayButton.IsKeyboardFocusWithin.Should().BeTrue();
                window.HandleShellShortcut(Key.B, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.K, ModifierKeys.Control).Should().BeFalse();
                window.HandleShellShortcut(Key.F1, ModifierKeys.None).Should().BeFalse();
                window.HandleShellShortcut(Key.D4, ModifierKeys.Control).Should().BeFalse();
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse();

                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                Pump();

                healthVm.IsOverlayOpen.Should().BeFalse();
                window.HealthOverlay.Visibility.Should().Be(Visibility.Collapsed);
                window.ShortcutsHelpButton.IsKeyboardFocusWithin.Should().BeTrue();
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
    public async Task Uninstalled_AmethystTool_is_reported_healthy_and_saves_baseline()
    {
        string steamDir = Path.Combine(_root, "CleanSteam");
        string stateDir = Path.Combine(_root, "CleanAppState");
        Directory.CreateDirectory(Path.Combine(steamDir, "config", "stplug-in"));
        File.WriteAllBytes(Path.Combine(steamDir, "steam.exe"), Encoding.UTF8.GetBytes("STEAM_EXE_V1"));
        File.WriteAllBytes(Path.Combine(steamDir, "steamclient64.dll"), Encoding.UTF8.GetBytes("STEAM_CLIENT64_V1"));

        var settings = new SettingsService(Path.Combine(_root, "clean-settings")) { SteamPathOverride = steamDir };
        var steam = new SteamService(settings);
        var cache = new CacheService(Path.Combine(_root, "clean-cache"));
        var gh = new GithubProxy(new NotFoundHandler());
        var notice = new DownloadNotice();
        var manifests = new InstallManifestService(Path.Combine(_root, "clean-manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice, manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var amethyst = new AmethystToolService(steam, gh, notice, manifests, removal, unlocker)
        {
            StateDirectoryOverride = Path.Combine(_root, "clean-amethyst-state"),
        };
        var scanner = new AmethystHealthScanService(steam, amethyst, manifests, stateDir);

        var report = await scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        report.EngineCheck.State.Should().Be(HealthCheckState.Healthy);
        report.CanReinstallEngine.Should().BeFalse();
        File.Exists(scanner.BaselineFilePath).Should().BeTrue();
        HealthScanPopupPolicy.ShouldShowPopup(HealthScanTrigger.Startup, report.OverallStatus, showPopupWhenHealthyOnStartup: false)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData("OpenSteamTools")]
    [InlineData("SteamTools")]
    [InlineData("Custom")]
    public async Task Another_active_backend_reports_AmethystTool_inactive_and_skips_dormant_logs(string selectedMode)
    {
        var h = CreateHealthyHarness();
        h.Settings.SelectedMode = selectedMode;

        // Even with leftover AmethystTool files and a dormant critical log line, another active
        // backend owns the slot so AmethystTool must report healthy/inactive rather than Critical.
        File.Delete(Path.Combine(h.SteamDir, "dwmapi.dll"));
        File.WriteAllText(
            Path.Combine(h.SteamDir, "amethysttool", "main.log"),
            "[2026-12-06 10:00:00.000] [error] [tid=1] old error from previous engine\n");

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        report.EngineCheck.State.Should().Be(HealthCheckState.Healthy);
        report.EngineCheck.Summary.Should().Be(Resources.Strings.Health_Check_Engine_InactiveBackend);
        report.LogsCheck.State.Should().Be(HealthCheckState.Healthy);
    }

    [Fact]
    public async Task Locked_steam_binary_is_reported_as_warning_rather_than_missing()
    {
        var h = CreateHealthyHarness();
        string clientPath = Path.Combine(h.SteamDir, "steamclient64.dll");
        using var exclusive = new FileStream(clientPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Attention);
        report.SteamCheck.State.Should().Be(HealthCheckState.Warning);
        report.SteamCheck.Summary.Should().Be(string.Format(Resources.Strings.Health_Check_Steam_Locked, "steamclient64.dll"));
        report.CanReinstallEngine.Should().BeFalse();
    }

    [Fact]
    public void Log_analyzer_avoids_benign_warning_false_positives_and_catches_real_hook_luajit_and_error_lines()
    {
        var benignOnly = AmethystHealthLogAnalyzer.AnalyzeSessionLines(
        [
            "[2026-12-06 18:00:00.000] [warning] [tid=1] [Http.cpp:170 Execute()] WinHttpSendRequest error: 12029",
            "[2026-12-06 18:00:01.000] [warning] [tid=1] [RemoteToml.cpp:145] RemoteToml(pattern/steamclient): mirror error: timeout",
            "[2026-12-06 18:00:02.000] [warning] [tid=1] [Ui.cpp:10] Failed to load icon: access denied",
            "[2026-12-06 18:00:03.000] [warning] [tid=1] [Sym.cpp:20] debug symbols not available",
            "[2026-12-06 18:00:04.000] [warning] [tid=1] [Cache.cpp:30] optional pattern cache missing",
        ]);
        benignOnly.CriticalCount.Should().Be(0);
        benignOnly.SandboxBlockCount.Should().Be(0);

        var realFailures = AmethystHealthLogAnalyzer.AnalyzeSessionLines(
        [
            "[2026-12-06 18:01:00.000] [error] [tid=1] [Loader.cpp:10] [info] metadata failed",
            "[2026-12-06 18:01:01.000] [warning] [tid=1] [Hooks.cpp:55] failed to hook GetAppOwnershipTicket",
            "[2026-12-06 18:01:02.000] [warning] [tid=1] [Hooks.cpp:60] MH_CreateHook failed",
            "[2026-12-06 18:01:03.000] [warning] [tid=1] [LuaHost.cpp:99] attempt to index global 'os' (a nil value)",
            "[2026-12-06 18:01:04.000] [warning] [tid=1] [LuaHost.cpp:100] http_post is only available in manifest.lua",
        ]);
        realFailures.CriticalCount.Should().Be(3);
        realFailures.SandboxBlockCount.Should().Be(2);
    }

    [Fact]
    public async Task Stale_errors_in_ancillary_logs_before_latest_main_session_are_ignored()
    {
        var h = CreateHealthyHarness();
        string logsDir = Path.Combine(h.SteamDir, "amethysttool");
        File.WriteAllText(
            Path.Combine(logsDir, "platform.log"),
            "[2026-12-01 09:00:00.000] [error] [tid=1] ancient failure from days ago\n");
        File.WriteAllText(
            Path.Combine(logsDir, "ipc.log"),
            "[2026-12-06 15:19:50.280] [info] [tid=29000] IPC clean\n");

        var report = await h.Scanner.ScanAsync();

        report.OverallStatus.Should().Be(HealthOverallStatus.Healthy);
        report.LogsCheck.State.Should().Be(HealthCheckState.Healthy);
    }

    [Fact]
    public async Task SteamUpdated_with_broken_engine_or_logs_disables_CanAcceptSteamBaseline_and_resolves_default_tools_dir()
    {
        var h = CreateHealthyHarness();
        // Verify ResolveToolsDirectory without toolsDirectoryOverride finds EffectiveToolsDir.
        Directory.CreateDirectory(h.Amethyst.EffectiveToolsDir);
        foreach (string tool in AmethystToolPlan.ToolFiles)
            File.WriteAllBytes(Path.Combine(h.Amethyst.EffectiveToolsDir, tool), Encoding.UTF8.GetBytes($"TOOL_{tool}_REAL"));

        var defaultScanner = new AmethystHealthScanService(h.Steam, h.Amethyst, h.Manifests, h.StateDir);
        (await defaultScanner.ScanAsync()).OverallStatus.Should().Be(HealthOverallStatus.Healthy);

        // Steam updates AND a required CLI is deleted -> Critical, cannot accept baseline while broken.
        File.WriteAllBytes(Path.Combine(h.SteamDir, "steamclient64.dll"), Encoding.UTF8.GetBytes("STEAM_V2"));
        File.Delete(Path.Combine(h.Amethyst.EffectiveToolsDir, "version_pin.exe"));

        var brokenAfterUpdate = await defaultScanner.ScanAsync();

        brokenAfterUpdate.OverallStatus.Should().Be(HealthOverallStatus.Critical);
        brokenAfterUpdate.SteamUpdated.Should().BeTrue();
        brokenAfterUpdate.CanReinstallEngine.Should().BeTrue();
        brokenAfterUpdate.CanAcceptSteamBaseline.Should().BeFalse("must not allow saving a broken state as healthy baseline");
    }

    [Fact]
    public async Task Incomplete_baseline_and_long_tail_log_line_are_handled_safely()
    {
        var h = CreateHealthyHarness();
        // Incomplete baseline (SteamClient64 null) must be treated as no baseline rather than SteamUpdated.
        Directory.CreateDirectory(h.StateDir);
        File.WriteAllText(
            h.Scanner.BaselineFilePath,
            $$"""
            {
              "SchemaVersion": 1,
              "RecordedAtUtc": "2026-12-06T00:00:00Z",
              "SteamPath": {{System.Text.Json.JsonSerializer.Serialize(h.SteamDir)}},
              "SteamExe": { "FileName": "steam.exe", "FileVersion": "1.0", "Sha256": "abc", "FileSizeBytes": 12, "LastWriteUtc": "2026-12-06T00:00:00Z" },
              "SteamClient64": null
            }
            """);

        // Write a > 64 KB single-line critical tail entry (no newline inside final 64 KB) to prove ReadTailLines preserves it.
        string hugePrefix = new('x', 70 * 1024);
        File.WriteAllText(
            Path.Combine(h.SteamDir, "amethysttool", "main.log"),
            $"[2026-12-06 18:05:00.000] {hugePrefix} failed to hook steamclient64.dll");

        var report = await h.Scanner.ScanAsync();

        report.SteamUpdated.Should().BeFalse();
        report.LogsCheck.State.Should().Be(HealthCheckState.Critical);
        report.OverallStatus.Should().Be(HealthOverallStatus.Critical);
    }

    [Fact]
    public void MainWindow_Escape_closes_HealthOverlay_before_ShortcutsOverlay_and_keeps_focus_on_baseline_confirm()
    {
        var h = CreateHealthyHarness();
        MainWindow? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var auth = new AuthService(new NotFoundHandler(), Path.Combine(_root, "auth2.dat"));
                var cache = new CacheService(Path.Combine(_root, "cache-z"));
                var onboarding = new OnboardingViewModel(auth, cache, h.Settings, null!, h.Steam, null!, h.Toast);
                var healthVm = new HealthScanViewModel(h.Scanner, h.Settings, h.Toast);
                var mainVm = new MainViewModel(auth, h.Steam, onboarding, h.Settings, healthScan: healthVm);
                window = new MainWindow(mainVm, new StubPageProvider(), h.Settings, h.Steam)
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
                Pump();

                // Open Shortcuts first, then open HealthOverlay above it.
                mainVm.IsKeyboardShortcutsOpen = true;
                Pump();
                healthVm.IsOverlayOpen = true;
                Pump();

                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                Pump();
                healthVm.IsOverlayOpen.Should().BeFalse("HealthOverlay sits on top and must close first");
                mainVm.IsKeyboardShortcutsOpen.Should().BeTrue("ShortcutsOverlay underneath must remain open after first Esc");

                window.HandleShellShortcut(Key.Escape, ModifierKeys.None).Should().BeTrue();
                Pump();
                mainVm.IsKeyboardShortcutsOpen.Should().BeFalse("second Esc closes ShortcutsOverlay");

                // Simulate collapsing AcceptBaselineButton while focused inside HealthOverlay.
                healthVm.LastReport = new AmethystHealthReport(
                    HealthOverallStatus.SteamUpdated,
                    DateTimeOffset.Now,
                    IsBaselineFirstRun: false,
                    SteamUpdated: true,
                    PreviousSteamVersion: "10.0.1",
                    CurrentSteamVersion: "10.0.2",
                    SteamCheck: new HealthCheckItem("steam", HealthCheckState.Warning, "Steam", "Updated"),
                    EngineCheck: new HealthCheckItem("engine", HealthCheckState.Healthy, "Engine", "OK"),
                    LogsCheck: new HealthCheckItem("logs", HealthCheckState.Healthy, "Logs", "OK"),
                    CanReinstallEngine: false,
                    CanAcceptSteamBaseline: true);
                healthVm.IsOverlayOpen = true;
                Pump();
                window.HealthOverlay.AcceptBaselineButton.Focus();
                Pump();

                healthVm.LastReport = healthVm.LastReport with
                {
                    OverallStatus = HealthOverallStatus.Healthy,
                    SteamUpdated = false,
                    CanAcceptSteamBaseline = false,
                    SteamCheck = new HealthCheckItem("steam", HealthCheckState.Healthy, "Steam", "OK"),
                };
                Pump();

                window.HealthOverlay.CloseHealthOverlayButton.IsKeyboardFocusWithin.Should().BeTrue(
                    "focus must stay trapped inside DialogCard when AcceptBaselineButton collapses");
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
    public async Task Settings_Maintenance_tab_wires_manual_scan_button_and_startup_toggle()
    {
        var h = CreateHealthyHarness();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            var auth = new AuthService(new NotFoundHandler(), Path.Combine(_root, "auth.dat"));
            var hubcap = new HubcapService(new NotFoundHandler(), TimeSpan.FromSeconds(5));
            var cache = new CacheService(Path.Combine(_root, "cache3"));
            var installer = new LuaInstaller(h.Steam, h.Settings, cache, new LuaVault(() => h.Steam.StPlugInDir, Path.Combine(_root, "vault")));
            var appList = new SteamAppListCache(Path.Combine(_root, "applist.json"), new NotFoundHandler());

            SettingsView? view = null;
            HealthScanViewModel? healthVm = null;

            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var settingsVm = new SettingsViewModel(h.Settings, auth, h.Steam, hubcap)
                {
                    SelectedCategory = SettingsCategory.BackupMaintenance,
                };
                var backupsVm = new BackupCleanupViewModel(new Services.Backups.BackupService(), h.Steam, h.Toast,
                    new Services.AppInfo.LaunchOptionsService(
                        () => Path.Combine(h.SteamDir, "appcache", "appinfo.vdf"),
                        () => false, () => { }, () => { },
                        new Services.AppInfo.LaunchModStore(Path.Combine(_root, "launchmods.json")),
                        Path.Combine(_root, "appinfo-bak")));
                var manifestVm = new ManifestBackupViewModel(h.Settings,
                    new Services.Backups.ManifestBackupService(h.Settings, h.Steam, installer, appList, h.Toast));
                healthVm = new HealthScanViewModel(h.Scanner, h.Settings, h.Toast);

                view = new SettingsView(settingsVm, backupsVm, manifestVm, healthVm);
                window = Offscreen(view, 900, 760);
                window.Show();
                Pump();

                view.HealthScanSection.IsVisible.Should().BeTrue();
                ReferenceEquals(view.HealthScanSection.ScanHealthNowButton.Command, healthVm.RunManualScanCommand).Should().BeTrue();
                view.HealthScanSection.ShowPopupOnHealthyToggle.IsChecked.Should().BeFalse();

                view.HealthScanSection.ShowPopupOnHealthyToggle.IsChecked = true;
                Pump();
                h.Settings.HealthScanShowPopupWhenHealthy.Should().BeTrue();
            });

            await host.On(_ => healthVm!.RunManualScanCommand.ExecuteAsync(null));
            host.On(_ =>
            {
                Pump();
                healthVm!.IsOverlayOpen.Should().BeTrue();
                view!.HealthScanSection.ViewLastHealthReportButton.IsVisible.Should().BeTrue();
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                window?.Close();
            });
        }
    }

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

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static IEnumerable<DependencyObject> VisualAll(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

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
