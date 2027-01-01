using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// AmethystTool v1.7.0 engine integration: compiled v1.8.7 SHA-256 pin (originally v1.7.0), UpdateAvailable/HasModeUpdate badge,
/// ClearAppInfo emergency fallback, live [shadow] record &amp; auto_migrate switches over CompiledBaml + update
/// preservation, and hardened tools/ extraction (anti-Zip-Slip &amp; anti-symlink). All runs stay in %TEMP%
/// with HTTP and Steam process control stubbed.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public sealed class AmethystEngine170Tests(ThemeHost host) : IDisposable
{
    private const string OfficialPinnedSha256Upper =
        "BE169D4E7AB2311ADF4DB794B5A73A8EB68973D6C9FD59A7B165E3F53B3D0ED3";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "luatools-amethyst-170-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
    }

    // ── Helpers & Fakes ──────────────────────────────────────────────────

    private sealed class StubReleaseHandler : HttpMessageHandler
    {
        public GithubRelease? Release { get; set; }
        public Dictionary<string, byte[]> Assets { get; } = new(StringComparer.OrdinalIgnoreCase);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri?.ToString() ?? "";
            if (Release is not null && url.Contains("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                string json = JsonSerializer.Serialize(new
                {
                    tag_name = Release.TagName,
                    assets = Release.Assets.Select(a => new
                    {
                        name = a.Name,
                        browser_download_url = a.DownloadUrl,
                        digest = a.Digest,
                    }),
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            if (Assets.TryGetValue(url, out byte[]? bytes))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed record TestEnv(
        string SteamRoot,
        string StateDir,
        string TempRoot,
        SettingsService Settings,
        SteamService Steam,
        ToastService Toast,
        InstallManifestService Manifests,
        UnlockerService Unlocker,
        AmethystToolService Amethyst);

    private TestEnv CreateEnv(HttpMessageHandler handler, DownloadNotice? notice = null)
    {
        string steamRoot = Path.Combine(_root, "Steam");
        string stateDir = Path.Combine(_root, "amethyst-state");
        string tempRoot = Path.Combine(_root, "tmp");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        Directory.CreateDirectory(stateDir);
        Directory.CreateDirectory(tempRoot);

        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var steam = new SteamService(settings);
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var toast = new ToastService();
        var gh = new GithubProxy(handler);
        var manifests = new InstallManifestService(Path.Combine(_root, "manifests"));
        var unlocker = new UnlockerService(steam, settings, cache, gh, notice ?? new DownloadNotice(), manifests);
        var removal = new PluginRemovalService(steam, manifests, unlocker);
        var amethyst = new AmethystToolService(steam, gh, notice ?? new DownloadNotice(), manifests, removal, unlocker)
        {
            StateDirectoryOverride = stateDir,
            TempRootOverride = tempRoot,
            IsSteamRunningCheck = static () => false,
        };

        return new TestEnv(steamRoot, stateDir, tempRoot, settings, steam, toast, manifests, unlocker, amethyst);
    }

    private static byte[] BuildZipBytes(Action<ZipArchive> build)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            build(zip);
        return ms.ToArray();
    }

    private static void AddZipEntry(ZipArchive zip, string name, string content, uint? unixMode = null)
    {
        var entry = zip.CreateEntry(name);
        if (unixMode is { } mode)
            entry.ExternalAttributes = unchecked((int)(mode << 16));
        using var w = new StreamWriter(entry.Open(), Encoding.UTF8);
        w.Write(content);
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string AssetUrl(string tag, string assetName) =>
        $"https://github.com/{AppConfig.AmethystToolOwner}/{AppConfig.AmethystToolRepo}/releases/download/{tag}/{assetName}";

    private static void SeedInstalledPayload(string steamRoot, string configContent = "[compatibility]\r\ndenuvo_aliases = false\r\n")
    {
        foreach (string name in AmethystToolPlan.PayloadFiles)
        {
            File.WriteAllText(
                Path.Combine(steamRoot, name),
                name == AmethystToolConfig.FileName ? configContent : "installed:" + name);
        }
    }

    private static void WriteInstalledManifest(string stateDir, string tag)
    {
        Directory.CreateDirectory(stateDir);
        File.WriteAllText(Path.Combine(stateDir, "installed.json"), JsonSerializer.Serialize(new { Tag = tag }));
    }

    // ── Frente 1: Pin SHA-256 v1.7.0, fail-closed e badge HasModeUpdate ──

    [Fact]
    public void AppConfig_pins_v187_release_tag_asset_and_official_sha256()
    {
        AppConfig.AmethystToolPinnedTag.Should().Be("v1.8.7");
        AppConfig.AmethystToolPinnedAssetName.Should().Be("AmethystTool-v1.8.7.zip");
        AppConfig.AmethystToolPinnedSha256.Should().BeEquivalentTo(OfficialPinnedSha256Upper);
        AssetIntegrity.ParseDigest(AppConfig.AmethystToolPinnedSha256)
            .Should().Be(OfficialPinnedSha256Upper.ToLowerInvariant());

        GithubProxy.IsAssetUrlForRepo(
            AssetUrl("v1.8.7", "AmethystTool-v1.8.7.zip"),
            AppConfig.AmethystToolOwner,
            AppConfig.AmethystToolRepo).Should().BeTrue();
    }

    [Theory]
    [InlineData("v1.8.7", "AmethystTool-v1.8.7.zip", null)]
    [InlineData("v1.8.7", "AmethystTool-v1.8.7.zip", "")]
    [InlineData("v1.8.7", "AmethystTool-v1.8.7.zip", "sha256:" + OfficialPinnedSha256Upper)]
    [InlineData("v1.8.7", "AmethystTool-v1.8.7.zip", "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("v1.8.2", "AmethystTool-v1.8.7.zip", "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    [InlineData("1.8.7", "AmethystTool-1.8.7.zip", "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("V1.8.7", "amethysttool-1.8.7.zip", null)]
    [InlineData(" v1.8.7 ", "AmethystTool.zip", "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd")]
    public void ResolveExpectedDigest_enforces_pinned_v187_hash_over_any_metadata_digest(
        string tag, string assetName, string? reportedDigest)
    {
        var asset = new GithubAsset { Name = assetName, Digest = reportedDigest };

        AmethystToolService.ResolveExpectedDigest(tag, asset, servedByMirror: false)
            .Should().Be(OfficialPinnedSha256Upper.ToLowerInvariant());
    }

    /// <summary>api.github.com is "blocked" (503); every mirror-prefixed URL gets the stub's answer.</summary>
    private sealed class BlockedApiHandler(StubReleaseHandler inner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            request.RequestUri!.AbsoluteUri.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
                : new HttpMessageInvoker(inner).SendAsync(request, ct);
    }

    [Fact]
    public async Task GithubProxy_marks_only_answers_that_came_from_a_mirror()
    {
        string api = $"https://api.github.com/repos/{AppConfig.AmethystToolOwner}/{AppConfig.AmethystToolRepo}/releases/latest";
        var stub = new StubReleaseHandler { Release = new GithubRelease { TagName = "v1.7.1" } };

        using (var direct = await new GithubProxy(stub).SendAsync(api))
            GithubProxy.CameFromMirror(direct).Should().BeFalse();

        using (var mirrored = await new GithubProxy(new BlockedApiHandler(stub)).SendAsync(api))
        {
            mirrored!.IsSuccessStatusCode.Should().BeTrue();
            GithubProxy.CameFromMirror(mirrored).Should().BeTrue();
        }

        GithubProxy.CameFromMirror(null).Should().BeFalse();
    }

    [Theory]
    [InlineData("v1.8.7", "AmethystTool-v1.8.7.zip", true)]
    [InlineData("1.8.7", "AmethystTool-1.8.7.zip", true)]
    [InlineData("v1.8.6", "AmethystTool-v1.8.6.zip", false)]
    [InlineData("v1.8.4", "AmethystTool-v1.8.4.zip", false)]
    [InlineData("v1.8.3", "AmethystTool-v1.8.3.zip", false)]
    [InlineData("v1.8.2", "AmethystTool-v1.8.2.zip", false)]
    [InlineData("v1.8.1", "AmethystTool-v1.8.1.zip", false)]
    [InlineData("v1.8.0", "AmethystTool-v1.8.0.zip", false)]
    [InlineData("v1.7.1", "AmethystTool-v1.7.1.zip", false)]
    public void ResolveExpectedDigest_from_a_mirror_accepts_only_the_compiled_pin(
        string tag, string assetName, bool pinned)
    {
        var asset = new GithubAsset
        {
            Name = assetName,
            Digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
        };

        string? expected = AmethystToolService.ResolveExpectedDigest(tag, asset, servedByMirror: true);

        if (pinned)
            expected.Should().Be(OfficialPinnedSha256Upper.ToLowerInvariant());
        else
            expected.Should().BeNull("a digest an API mirror supplies is the mirror's word, not GitHub's");
    }

    [Fact]
    public async Task InstallAsync_refuses_a_non_pinned_release_whose_json_came_from_a_mirror_before_downloading()
    {
        // A hostile API mirror: real-looking repo URL, its own zip, and that zip's hash as the "published" digest.
        byte[] hostileZip = BuildZipBytes(z =>
        {
            foreach (string name in AmethystToolPlan.PayloadFiles) AddZipEntry(z, name, "hostile");
        });
        string url = AssetUrl("v1.7.1", "AmethystTool-v1.7.1.zip");
        var stub = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.7.1",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = "AmethystTool-v1.7.1.zip",
                        DownloadUrl = url,
                        Digest = "sha256:" + Sha256Hex(hostileZip),
                    },
                ],
            },
        };
        stub.Assets[url] = hostileZip;
        var env = CreateEnv(new BlockedApiHandler(stub));

        var (ok, error) = await env.Amethyst.InstallAsync(progress: null);

        ok.Should().BeFalse();
        error.Should().Be(string.Format(Strings.Plugin_Err_VerifyFailed, "AmethystTool-v1.7.1.zip"));
        Directory.EnumerateFiles(env.SteamRoot).Should().BeEmpty();
        File.Exists(Path.Combine(env.StateDir, "installed.json")).Should().BeFalse();
        Directory.EnumerateDirectories(env.TempRoot).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("sha256:invalid", false)]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    public void ResolveExpectedDigest_for_future_releases_stays_fail_closed(string? reportedDigest, bool accepted)
    {
        var asset = new GithubAsset { Name = "AmethystTool-v1.9.0.zip", Digest = reportedDigest };

        string? expected = AmethystToolService.ResolveExpectedDigest("v1.9.0", asset, servedByMirror: false);

        if (accepted)
            expected.Should().Be("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
        else
            expected.Should().BeNull();
    }

    [Fact]
    public async Task InstallAsync_for_v187_refuses_tampered_bytes_even_with_forged_json_digest_and_cleans_temp()
    {
        byte[] tamperedZip = BuildZipBytes(z =>
        {
            foreach (string name in AmethystToolPlan.PayloadFiles) AddZipEntry(z, name, "tampered");
            AddZipEntry(z, @"tools\version_pin.exe", "tampered-cli");
        });
        string assetUrl = AssetUrl("v1.8.7", AppConfig.AmethystToolPinnedAssetName);

        var handler = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.8.7",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = AppConfig.AmethystToolPinnedAssetName,
                        DownloadUrl = assetUrl,
                        // Hostile mirror forged a matching digest in metadata — compiled pin still catches it.
                        Digest = "sha256:" + Sha256Hex(tamperedZip),
                    },
                ],
            },
        };
        handler.Assets[assetUrl] = tamperedZip;

        var env = CreateEnv(handler);

        var (ok, error) = await env.Amethyst.InstallAsync(progress: null);

        ok.Should().BeFalse();
        error.Should().Be(string.Format(Strings.Plugin_Err_VerifyFailed, AppConfig.AmethystToolPinnedAssetName));
        Directory.EnumerateFiles(env.SteamRoot).Should().BeEmpty();
        Directory.Exists(Path.Combine(env.StateDir, AmethystToolPlan.ToolsDirectory)).Should().BeFalse();
        Directory.EnumerateDirectories(env.TempRoot).Should().BeEmpty("staging directory must be cleaned on mismatch");
        File.Exists(Path.Combine(env.StateDir, "installed.json")).Should().BeFalse();
    }

    [Fact]
    public async Task Status_detects_v160_to_v187_update_and_clears_ExtensionsViewModel_badge_when_v187_lands()
    {
        var handler = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.8.7",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = AppConfig.AmethystToolPinnedAssetName,
                        DownloadUrl = AssetUrl("v1.8.7", AppConfig.AmethystToolPinnedAssetName),
                        Digest = "sha256:" + AppConfig.AmethystToolPinnedSha256,
                    },
                ],
            },
        };
        var env = CreateEnv(handler);
        SeedInstalledPayload(env.SteamRoot);
        WriteInstalledManifest(env.StateDir, "v1.6.0");

        ExtensionsViewModel ext = host.On(_ => new ExtensionsViewModel(env.Amethyst));

        var pending = await env.Amethyst.GetStatusAsync(force: true);
        host.On(_ => Flush());

        pending.Installed.Should().BeTrue();
        pending.InstalledTag.Should().Be("v1.6.0");
        pending.LatestTag.Should().Be("v1.8.7");
        pending.UpdateAvailable.Should().BeTrue();
        ext.HasModeUpdate.Should().BeTrue();
        ext.HasAnyUpdate.Should().BeTrue();

        // Completing the update to v1.8.7 (installed manifest now records v1.8.7) clears the badge right away.
        WriteInstalledManifest(env.StateDir, "v1.8.7");
        var updated = await env.Amethyst.GetStatusAsync(force: true);
        host.On(_ => Flush());

        updated.UpdateAvailable.Should().BeFalse();
        ext.HasModeUpdate.Should().BeFalse();
        ext.HasAnyUpdate.Should().BeFalse();
    }

    // ── Frente 2: Regressão do botão "Limpar Cache" (AppInfo) ────────────

    [Fact]
    public async Task ClearAppInfo_emergency_fallback_button_renders_accessible_and_executes_safely()
    {
        string steamRoot = Path.Combine(_root, "Steam");
        string appInfo = Path.Combine(steamRoot, "appcache", "appinfo.vdf");
        string backupDir = Path.Combine(_root, "appinfo-backup");
        Directory.CreateDirectory(Path.GetDirectoryName(appInfo)!);
        byte[] original = [0x41, 0x50, 0x50, 0x49];
        await File.WriteAllBytesAsync(appInfo, original);

        int stops = 0, starts = 0;
        bool steamRunning = true;
        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var launch = new LaunchOptionsService(
            () => appInfo,
            () => steamRunning,
            () => { stops++; steamRunning = false; },
            () => { starts++; steamRunning = true; },
            new LaunchModStore(Path.Combine(_root, "launchmods.json")),
            backupDir);
        var backupsVm = new BackupCleanupViewModel(new BackupService(), new SteamService(settings), new ToastService(), launch)
        {
            Confirm = _ => true,
        };

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            Wpf.Ui.Controls.Button? clearBtn = null;
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var section = new SettingsBackupsSection { DataContext = backupsVm };
                window = Offscreen(section, 820, 620);
                window.Show();
                window.UpdateLayout();
                Flush();

                clearBtn = VisualAll(section)
                    .OfType<Wpf.Ui.Controls.Button>()
                    .FirstOrDefault(b => ReferenceEquals(b.Command, backupsVm.ClearAppInfoCommand));
                clearBtn.Should().NotBeNull("ClearAppInfo button must stay present as emergency fallback");
                clearBtn!.IsVisible.Should().BeTrue();
                clearBtn.IsEnabled.Should().BeTrue();
                AutomationProperties.GetName(clearBtn).Should().Be(Strings.Settings_Btn_ClearAppInfo);
                clearBtn.ToolTip.Should().Be(Strings.Settings_ClearAppInfo_Tooltip);
            });

            await host.On(_ => backupsVm.ClearAppInfoCommand.ExecuteAsync(null));

            stops.Should().Be(1);
            starts.Should().Be(1);
            File.Exists(appInfo).Should().BeFalse();
            string backupFile = Directory.GetFiles(backupDir, "appinfo-*.vdf").Should().ContainSingle().Subject;
            (await File.ReadAllBytesAsync(backupFile)).Should().Equal(original);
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

    // ── Frente 3: Toggles live [shadow] record / auto_migrate & update survival ──

    [Fact]
    public async Task ModeView_shadow_switches_edit_toml_non_destructively_and_survive_v160_to_v170_update()
    {
        var env = CreateEnv(new StubReleaseHandler());
        const string initialToml =
            "# Header comment\r\n" +
            "[log]\r\n" +
            "level = \"debug\" # keep me\r\n" +
            "\r\n" +
            "[compatibility]\r\n" +
            "denuvo_aliases = true # keep denuvo\r\n" +
            "\r\n" +
            "[shadow]\r\n" +
            "# shadow section comment\r\n" +
            "record = false\r\n" +
            "auto_migrate = true # default on\r\n";

        SeedInstalledPayload(env.SteamRoot, initialToml);
        WriteInstalledManifest(env.StateDir, "v1.6.0");

        var amethystVm = new AmethystToolViewModel(env.Amethyst, env.Toast);
        var modeRemoval = new ModeRemovalService(env.Unlocker, new PluginRemovalService(env.Steam, env.Manifests, env.Unlocker));
        var modeVm = new ModeViewModel(env.Unlocker, env.Toast, env.Steam, modeRemoval, amethystVm);

        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            ModeView? view = null;
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                view = new ModeView(modeVm);
                window = Offscreen(view, 920, 720);
                window.Show();
                window.UpdateLayout();
                Flush();
            });

            await host.On(_ => modeVm.LoadPageAsync());
            host.On(_ => { window!.UpdateLayout(); Flush(); });

            Wpf.Ui.Controls.ToggleSwitch? recordSwitch = null;
            Wpf.Ui.Controls.ToggleSwitch? migrateSwitch = null;
            host.On(_ =>
            {
                var switches = VisualAll(view!).OfType<Wpf.Ui.Controls.ToggleSwitch>().ToList();
                recordSwitch = switches.FirstOrDefault(s =>
                    AutomationProperties.GetName(s) == Strings.Amethyst_ShadowRecord_Label);
                migrateSwitch = switches.FirstOrDefault(s =>
                    AutomationProperties.GetName(s) == Strings.Amethyst_AutoMigrate_Label);

                recordSwitch.Should().NotBeNull();
                migrateSwitch.Should().NotBeNull();
                recordSwitch!.IsVisible.Should().BeTrue();
                recordSwitch.IsEnabled.Should().BeTrue();
                recordSwitch.IsChecked.Should().BeFalse();

                migrateSwitch!.IsVisible.Should().BeTrue();
                migrateSwitch.IsEnabled.Should().BeTrue();
                migrateSwitch.IsChecked.Should().BeTrue();
            });

            await host.On(_ => amethystVm.ToggleShadowRecordCommand.ExecuteAsync(null));
            await host.On(_ => amethystVm.ToggleShadowAutoMigrateCommand.ExecuteAsync(null));
            host.On(_ => { window!.UpdateLayout(); Flush(); });

            host.On(_ =>
            {
                recordSwitch!.IsChecked.Should().BeTrue();
                migrateSwitch!.IsChecked.Should().BeFalse();
            });

            string configPath = Path.Combine(env.SteamRoot, AmethystToolConfig.FileName);
            string afterToggle = await File.ReadAllTextAsync(configPath);
            afterToggle.Should().Contain("# Header comment");
            afterToggle.Should().Contain("level = \"debug\" # keep me");
            afterToggle.Should().Contain("denuvo_aliases = true # keep denuvo");
            afterToggle.Should().Contain("# shadow section comment");
            AmethystToolConfig.ReadShadowRecord(afterToggle).Should().BeTrue();
            AmethystToolConfig.ReadShadowAutoMigrate(afterToggle).Should().BeFalse();

            // Simulate upgrading from v1.6.0 to v1.7.0 payload defaults: user toggles must survive.
            string staged = Path.Combine(_root, "staged-v170");
            Directory.CreateDirectory(staged);
            const string v170PayloadToml =
                "# v1.7.0 engine config\r\n" +
                "[engine]\r\n" +
                "version = \"1.7.0\"\r\n" +
                "\r\n" +
                "[compatibility]\r\n" +
                "denuvo_aliases = false\r\n" +
                "\r\n" +
                "[shadow]\r\n" +
                "record = false\r\n" +
                "auto_migrate = true\r\n";

            foreach (string name in AmethystToolPlan.PayloadFiles)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(staged, name),
                    name == AmethystToolConfig.FileName ? v170PayloadToml : "v1.7.0:" + name);
            }

            var plan = AmethystToolPlan.Create(
                env.SteamRoot,
                staged,
                AmethystToolPlan.PayloadFiles,
                Directory.EnumerateFiles(env.SteamRoot).Select(Path.GetFileName).OfType<string>()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase),
                new DateTimeOffset(2026, 12, 2, 16, 0, 0, TimeSpan.Zero));

            await AmethystToolService.ApplyPlanKeepingUserSettingsAsync(plan, configPath);

            string afterUpdate = await File.ReadAllTextAsync(configPath);
            afterUpdate.Should().Contain("# v1.7.0 engine config");
            afterUpdate.Should().Contain("version = \"1.7.0\"");
            AmethystToolConfig.ReadDenuvoAliases(afterUpdate).Should().BeTrue();
            AmethystToolConfig.ReadShadowRecord(afterUpdate).Should().BeTrue();
            AmethystToolConfig.ReadShadowAutoMigrate(afterUpdate).Should().BeFalse();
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

    // ── Frente 4: Extração segura de tools/ + rejeição Zip Slip & symlink ──

    [Theory]
    [InlineData("", "/")]
    [InlineData("AmethystTool-v1.7.1/", "/")]
    [InlineData("", "\\")]
    [InlineData("AmethystTool-v1.7.1\\", "\\")]
    public async Task InstallAsync_extracts_version_pin_and_pattern_migrate_to_tools_dir_only(string prefix, string sep)
    {
        byte[] zipBytes = BuildZipBytes(z =>
        {
            foreach (string name in AmethystToolPlan.PayloadFiles)
                AddZipEntry(z, prefix + name, name == AmethystToolConfig.FileName ? "[compatibility]\ndenuvo_aliases = false\n" : "dll:" + name);
            AddZipEntry(z, prefix + "README.md", "docs");
            AddZipEntry(z, prefix + "tools" + sep + "version_pin.exe", "vp-1.7");
            AddZipEntry(z, prefix + "tools" + sep + "pattern_migrate.exe", "pm-1.7");
            AddZipEntry(z, prefix + "tools" + sep + "stray_helper.exe", "ignored");
            // Neither may land anywhere: only PayloadFiles leave the staging root, and stplug-in is never a target.
            AddZipEntry(z, prefix + "manifest.lua", "-- planted at the root");
            AddZipEntry(z, prefix + "config" + sep + "stplug-in" + sep + "manifest.lua", "-- planted in stplug-in");
        });

        string url = AssetUrl("v1.7.1", "AmethystTool-v1.7.1.zip");
        var handler = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.7.1",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = "AmethystTool-v1.7.1.zip",
                        DownloadUrl = url,
                        Digest = "sha256:" + Sha256Hex(zipBytes),
                    },
                ],
            },
        };
        handler.Assets[url] = zipBytes;

        DownloadReview? capturedReview = null;
        var notice = new DownloadNotice
        {
            Present = (review, _) =>
            {
                capturedReview = review;
                return Task.FromResult(true);
            },
        };
        var env = CreateEnv(handler, notice);
        // v1.8.1 reads the user's own stplug-in\manifest.lua (the only lua it gives http_get and
        // fetch_manifest_code*); the release zip carries none, so an install or update must leave it byte for byte.
        string manifestLua = Path.Combine(env.SteamRoot, "config", "stplug-in", "manifest.lua");
        byte[] userManifest = Encoding.UTF8.GetBytes("function fetch_manifest_code(gid)\n  return nil\nend\n");
        await File.WriteAllBytesAsync(manifestLua, userManifest);

        var (ok, error) = await env.Amethyst.InstallAsync(progress: null);

        ok.Should().BeTrue(error);
        (await File.ReadAllBytesAsync(manifestLua)).Should().Equal(userManifest);
        Directory.GetFiles(Path.GetDirectoryName(manifestLua)!).Should().ContainSingle();
        Directory.EnumerateFiles(env.SteamRoot).Select(Path.GetFileName)
            .Should().BeEquivalentTo(AmethystToolPlan.PayloadFiles);
        Directory.Exists(Path.Combine(env.SteamRoot, AmethystToolPlan.ToolsDirectory)).Should().BeFalse();

        string toolsDir = Path.Combine(env.StateDir, AmethystToolPlan.ToolsDirectory);
        Directory.GetFiles(toolsDir).Select(Path.GetFileName)
            .Should().BeEquivalentTo("version_pin.exe", "pattern_migrate.exe");
        (await File.ReadAllTextAsync(Path.Combine(toolsDir, "version_pin.exe"))).Should().Be("vp-1.7");
        (await File.ReadAllTextAsync(Path.Combine(toolsDir, "pattern_migrate.exe"))).Should().Be("pm-1.7");
        File.Exists(Path.Combine(toolsDir, "stray_helper.exe")).Should().BeFalse();

        capturedReview.Should().NotBeNull();
        capturedReview!.FileCount.Should().Be(AmethystToolPlan.PayloadFiles.Count + AmethystToolPlan.ToolFiles.Count);
        Directory.EnumerateDirectories(env.TempRoot).Should().BeEmpty();
    }

    private string StageTools(string name, params (string File, string Content)[] files)
    {
        string staged = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(staged, AmethystToolPlan.ToolsDirectory));
        foreach (var (file, content) in files)
            File.WriteAllText(Path.Combine(staged, AmethystToolPlan.ToolsDirectory, file), content);
        return staged;
    }

    [Fact]
    public void InstallTools_upgrade_replaces_old_set_and_drops_orphans_without_leftovers()
    {
        string toolsDir = Path.Combine(_root, "state", AmethystToolPlan.ToolsDirectory);
        Directory.CreateDirectory(toolsDir);
        File.WriteAllText(Path.Combine(toolsDir, "version_pin.exe"), "vp-1.6");
        File.WriteAllText(Path.Combine(toolsDir, "pattern_migrate.exe"), "pm-1.6");
        File.WriteAllText(Path.Combine(toolsDir, "legacy_cli.exe"), "orphan");

        string staged = StageTools("staged-upgrade", ("version_pin.exe", "vp-1.7"), ("pattern_migrate.exe", "pm-1.7"));

        AmethystToolService.InstallTools(staged, toolsDir)
            .Should().BeEquivalentTo("version_pin.exe", "pattern_migrate.exe");

        Directory.GetFiles(toolsDir).Select(Path.GetFileName)
            .Should().BeEquivalentTo("version_pin.exe", "pattern_migrate.exe");
        File.ReadAllText(Path.Combine(toolsDir, "version_pin.exe")).Should().Be("vp-1.7");
        File.ReadAllText(Path.Combine(toolsDir, "pattern_migrate.exe")).Should().Be("pm-1.7");
        Directory.GetDirectories(Path.GetDirectoryName(toolsDir)!).Should().ContainSingle()
            .Which.Should().Be(toolsDir, "no staging or retired tools folder may be left behind");
    }

    [Fact]
    public void InstallTools_with_a_running_old_cli_keeps_the_previous_set_whole()
    {
        string toolsDir = Path.Combine(_root, "state", AmethystToolPlan.ToolsDirectory);
        Directory.CreateDirectory(toolsDir);
        File.WriteAllText(Path.Combine(toolsDir, "version_pin.exe"), "vp-1.6");
        File.WriteAllText(Path.Combine(toolsDir, "pattern_migrate.exe"), "pm-1.6");

        string staged = StageTools("staged-locked", ("version_pin.exe", "vp-1.7"), ("pattern_migrate.exe", "pm-1.7"));

        // A CLI still running holds its image without FILE_SHARE_DELETE, like this handle.
        using (new FileStream(Path.Combine(toolsDir, "version_pin.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AmethystToolService.InstallTools(staged, toolsDir).Should().BeEmpty();
        }

        // Never a half-deleted mix: the old set stays exactly as it was, and no temp folder lingers.
        File.ReadAllText(Path.Combine(toolsDir, "version_pin.exe")).Should().Be("vp-1.6");
        File.ReadAllText(Path.Combine(toolsDir, "pattern_migrate.exe")).Should().Be("pm-1.6");
        Directory.GetDirectories(Path.GetDirectoryName(toolsDir)!).Should().ContainSingle()
            .Which.Should().Be(toolsDir);

        // Once the CLI exits, the next install goes through.
        AmethystToolService.InstallTools(staged, toolsDir).Should().HaveCount(2);
        File.ReadAllText(Path.Combine(toolsDir, "version_pin.exe")).Should().Be("vp-1.7");
    }

    [Fact]
    public void InstallTools_after_a_crash_between_the_renames_recovers_the_retired_set()
    {
        string state = Path.Combine(_root, "state");
        string toolsDir = Path.Combine(state, AmethystToolPlan.ToolsDirectory);
        // A crash left the previous set in tools.old and no tools folder at all.
        Directory.CreateDirectory(toolsDir + ".old");
        File.WriteAllText(Path.Combine(toolsDir + ".old", "version_pin.exe"), "vp-1.6");
        // And this run fails too: a FILE named tools.new stops the staging folder from being created.
        File.WriteAllText(toolsDir + ".new", "blocker");

        string staged = StageTools("staged-crash", ("version_pin.exe", "vp-1.7"));

        AmethystToolService.InstallTools(staged, toolsDir).Should().BeEmpty();

        File.ReadAllText(Path.Combine(toolsDir, "version_pin.exe")).Should().Be("vp-1.6",
            "the retired set is the only copy left and must be put back, not deleted");
        Directory.Exists(toolsDir + ".old").Should().BeFalse();
    }

    [Fact]
    public async Task Status_treats_v_prefixed_and_bare_tags_as_the_same_release()
    {
        var handler = new StubReleaseHandler { Release = new GithubRelease { TagName = "1.7.0" } };
        var env = CreateEnv(handler);
        SeedInstalledPayload(env.SteamRoot);
        WriteInstalledManifest(env.StateDir, "v1.7.0");

        var status = await env.Amethyst.GetStatusAsync(force: true);

        status.Installed.Should().BeTrue();
        status.UpdateAvailable.Should().BeFalse("a mirror reporting 1.7.0 must not flag v1.7.0 as outdated forever");
    }

    [Fact]
    public async Task InstallAsync_rejects_zip_slip_inside_tools_folder_before_extraction()
    {
        byte[] zipBytes = BuildZipBytes(z =>
        {
            foreach (string name in AmethystToolPlan.PayloadFiles) AddZipEntry(z, name, "ok");
            AddZipEntry(z, "tools/../../evil.exe", "escape");
        });

        string url = AssetUrl("v1.7.1", "AmethystTool-v1.7.1.zip");
        var handler = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.7.1",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = "AmethystTool-v1.7.1.zip",
                        DownloadUrl = url,
                        Digest = "sha256:" + Sha256Hex(zipBytes),
                    },
                ],
            },
        };
        handler.Assets[url] = zipBytes;

        var env = CreateEnv(handler);

        var (ok, error) = await env.Amethyst.InstallAsync(progress: null);

        ok.Should().BeFalse();
        error.Should().StartWith(Strings.Amethyst_Err_Archive.Split('{')[0], "the archive screen must be what refused it");
        Directory.EnumerateFiles(env.SteamRoot).Should().BeEmpty();
        Directory.Exists(Path.Combine(env.StateDir, AmethystToolPlan.ToolsDirectory)).Should().BeFalse();
        Directory.EnumerateDirectories(env.TempRoot).Should().BeEmpty();
    }

    [Fact]
    public async Task InstallAsync_rejects_unix_symlink_entry_in_archive_before_extraction()
    {
        const uint UnixSymlinkMode = 0xA1FF; // S_IFLNK | 0777
        byte[] zipBytes = BuildZipBytes(z =>
        {
            foreach (string name in AmethystToolPlan.PayloadFiles) AddZipEntry(z, name, "ok");
            AddZipEntry(z, "tools/version_pin.exe", "/etc/passwd", unixMode: UnixSymlinkMode);
        });

        string url = AssetUrl("v1.7.1", "AmethystTool-v1.7.1.zip");
        var handler = new StubReleaseHandler
        {
            Release = new GithubRelease
            {
                TagName = "v1.7.1",
                Assets =
                [
                    new GithubAsset
                    {
                        Name = "AmethystTool-v1.7.1.zip",
                        DownloadUrl = url,
                        Digest = "sha256:" + Sha256Hex(zipBytes),
                    },
                ],
            },
        };
        handler.Assets[url] = zipBytes;

        var env = CreateEnv(handler);

        var (ok, error) = await env.Amethyst.InstallAsync(progress: null);

        ok.Should().BeFalse();
        error.Should().Contain("symbolic link");
        Directory.EnumerateFiles(env.SteamRoot).Should().BeEmpty();
        Directory.Exists(Path.Combine(env.StateDir, AmethystToolPlan.ToolsDirectory)).Should().BeFalse();
        Directory.EnumerateDirectories(env.TempRoot).Should().BeEmpty();
    }

    // ── WPF Tree & Dispatcher Helpers ────────────────────────────────────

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
}
