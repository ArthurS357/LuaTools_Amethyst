using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Engine v1.5.1 integration: the new <c>[manifest] failover</c> / <c>[shadow] record</c> keys, the
/// "clear content cache" rescue (appinfo.vdf), and the <c>tools\</c> CLIs the release archive now carries.
/// Steam process control is stubbed: a unit test must never close the developer's Steam.
/// </summary>
public class AmethystEngine151Tests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AmethystEngine151Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
        GC.SuppressFinalize(this);
    }

    // ── TOML ──────────────────────────────────────────────────────────────────

    private const string PreV151 =
        "[manifest]\n" +
        "url = \"wudrm\"\n" +
        "\n" +
        "[compatibility]\n" +
        "denuvo_aliases = false\n";

    private const string V151 =
        "[manifest]\n" +
        "url = \"wudrm\"\n" +
        "failover = false # off by hand\n" +
        "\n" +
        "[compatibility]\n" +
        "denuvo_aliases = false\n" +
        "\n" +
        "[shadow]\n" +
        "record = true\n";

    [Fact]
    public void A_config_from_before_v151_reads_the_engine_defaults()
    {
        AmethystToolConfig.ReadManifestFailover(PreV151).Should().BeTrue();
        AmethystToolConfig.ReadShadowRecord(PreV151).Should().BeFalse();
        AmethystToolConfig.ReadManifestFailover("").Should().BeTrue();
    }

    [Fact]
    public void Explicit_values_are_read_including_a_trailing_comment()
    {
        AmethystToolConfig.ReadManifestFailover(V151).Should().BeFalse();
        AmethystToolConfig.ReadShadowRecord(V151).Should().BeTrue();
    }

    [Theory]
    [InlineData("[manifest]\nfailover = \"yes\"\n")]          // not a boolean
    [InlineData("[manifest.extra]\nfailover = false\n")]     // a sub-table, not [manifest]
    [InlineData("[other]\nfailover = false\n")]              // another table's key
    [InlineData("[manifest]\nfailover_budget = false\n")]    // a longer key with the same prefix
    [InlineData("x = \"\"\"\n[manifest]\nfailover = false\n\"\"\"\n")] // inside a multi-line string
    public void Anything_but_a_real_manifest_failover_reads_as_the_default(string toml) =>
        AmethystToolConfig.ReadManifestFailover(toml).Should().BeTrue();

    [Fact]
    public void A_dotted_root_key_is_read() =>
        AmethystToolConfig.ReadManifestFailover("manifest.failover = false\n[log]\n").Should().BeFalse();

    [Fact]
    public void Toggling_denuvo_mode_leaves_the_new_sections_byte_for_byte()
    {
        string updated = AmethystToolConfig.SetDenuvoAliases(V151, true);

        updated.Should().Be(V151.Replace("denuvo_aliases = false", "denuvo_aliases = true"));
        AmethystToolConfig.ReadManifestFailover(updated).Should().BeFalse();
        AmethystToolConfig.ReadShadowRecord(updated).Should().BeTrue();
    }

    // ── Clear content cache (appinfo.vdf) ─────────────────────────────────────

    private int _stops, _starts;
    private bool _running;
    private bool _stopCloses = true; // false: a Steam that ignores the stop

    private (LaunchOptionsService Service, string AppInfo, string BackupDir) ClearSetup(byte[] content)
    {
        string appInfo = Path.Combine(_dir, "appcache", "appinfo.vdf");
        string backupDir = Path.Combine(_dir, "appcache", "luatools-backup");
        Directory.CreateDirectory(Path.GetDirectoryName(appInfo)!);
        File.WriteAllBytes(appInfo, content);
        var service = new LaunchOptionsService(() => appInfo, () => _running,
            () => { _stops++; if (_stopCloses) _running = false; }, () => _starts++, new LaunchModStore(Path.Combine(_dir, "launchmods.json")), backupDir);
        return (service, appInfo, backupDir);
    }

    [Fact]
    public void Clearing_appinfo_keeps_its_exact_bytes_in_the_backup_folder()
    {
        byte[] original = Encoding.UTF8.GetBytes("appinfo-bytes");
        var (service, appInfo, backupDir) = ClearSetup(original);

        var result = service.ClearAppInfo();

        result.Ok.Should().BeTrue();
        File.Exists(appInfo).Should().BeFalse();
        var backups = Directory.GetFiles(backupDir, "appinfo-*.vdf");
        backups.Should().ContainSingle();
        File.ReadAllBytes(backups[0]).Should().Equal(original);
    }

    [Fact]
    public void A_running_steam_is_closed_first_and_restarted_after()
    {
        var (service, _, _) = ClearSetup([1, 2, 3]);
        _running = true;

        var result = service.ClearAppInfo();

        result.Ok.Should().BeTrue();
        result.SteamWasRunning.Should().BeTrue();
        _stops.Should().Be(1);
        _starts.Should().Be(1);
    }

    [Fact]
    public void A_steam_that_will_not_close_leaves_appinfo_untouched()
    {
        byte[] original = [9, 8, 7];
        var (service, appInfo, backupDir) = ClearSetup(original);
        _running = true;
        _stopCloses = false;

        var result = service.ClearAppInfo();

        result.Ok.Should().BeFalse();
        _stops.Should().Be(1);
        _starts.Should().Be(0);
        File.ReadAllBytes(appInfo).Should().Equal(original);
        Directory.Exists(backupDir).Should().BeFalse();
    }

    [Fact]
    public void A_locked_appinfo_is_a_reported_failure_with_the_file_intact()
    {
        byte[] original = [4, 5, 6];
        var (service, appInfo, _) = ClearSetup(original);

        ApplyResult result;
        using (File.Open(appInfo, FileMode.Open, FileAccess.Read, FileShare.None))
            result = service.ClearAppInfo();

        result.Ok.Should().BeFalse();
        File.ReadAllBytes(appInfo).Should().Equal(original);
    }

    [Fact]
    public void Clearing_twice_keeps_one_backup_and_never_evicts_it_for_a_stray_file()
    {
        var (service, appInfo, backupDir) = ClearSetup([1]);
        Directory.CreateDirectory(backupDir);
        File.WriteAllText(Path.Combine(backupDir, "appinfo-old.vdf"), "stray");
        File.WriteAllText(Path.Combine(backupDir, "appinfo-20200101-000000.vdf"), "ancient");

        service.ClearAppInfo().Ok.Should().BeTrue();
        File.WriteAllBytes(appInfo, [2]);
        service.ClearAppInfo().Ok.Should().BeTrue();

        var names = Directory.GetFiles(backupDir).Select(Path.GetFileName).ToList();
        names.Should().Contain("appinfo-old.vdf");                     // no stamp: never pruned
        names.Should().NotContain("appinfo-20200101-000000.vdf");      // older stamped backup: pruned
        names.Where(n => LaunchOptionsService.BackupStamp(n!) is not null).Should().ContainSingle();
        File.ReadAllBytes(Directory.GetFiles(backupDir, "appinfo-2*.vdf").Single()).Should().Equal([2]);
    }

    [Fact]
    public void The_cli_folder_lives_under_the_migrated_app_data_folder()
    {
        AmethystToolService.ToolsDir.Should().StartWith(AppDataMigrator.CurrentDirectory + Path.DirectorySeparatorChar);
        AmethystToolService.ToolsDir.Should().NotStartWith(AppDataMigrator.LegacyDirectory + Path.DirectorySeparatorChar);
    }

    [Fact]
    public void Clis_already_extracted_under_the_legacy_folder_come_along_with_the_migration()
    {
        string legacy = Path.Combine(_dir, AppDataMigrator.LegacyFolderName);
        string current = Path.Combine(_dir, AppDataMigrator.CurrentFolderName);
        string legacyTools = Path.Combine(legacy, "amethysttool", AmethystToolPlan.ToolsDirectory);
        Directory.CreateDirectory(legacyTools);
        foreach (string name in AmethystToolPlan.ToolFiles)
            File.WriteAllText(Path.Combine(legacyTools, name), "cli " + name);

        AppDataMigrator.MigrateIfNeeded(legacy, current, _ => { }).Should().BeTrue();

        // Same relative layout ToolsDir uses, so the GUI finds them without a reinstall.
        string relative = Path.GetRelativePath(AppDataMigrator.CurrentDirectory, AmethystToolService.ToolsDir);
        foreach (string name in AmethystToolPlan.ToolFiles)
        {
            File.ReadAllText(Path.Combine(current, relative, name)).Should().Be("cli " + name);
            File.Exists(Path.Combine(legacyTools, name)).Should().BeTrue("the legacy copy stays for upstream");
        }
    }

    [Fact]
    public void A_later_release_without_a_cli_does_not_leave_the_old_copy()
    {
        string toolsDir = Path.Combine(_dir, "state", "tools");
        Directory.CreateDirectory(toolsDir);
        File.WriteAllText(Path.Combine(toolsDir, "version_pin.exe"), "stale");
        string staged = Path.Combine(_dir, "no-tools");
        Directory.CreateDirectory(staged);

        AmethystToolService.InstallTools(staged, toolsDir);

        Directory.Exists(toolsDir).Should().BeFalse();
    }

    [Fact]
    public void No_appinfo_is_a_reported_failure_not_a_crash()
    {
        var (service, appInfo, _) = ClearSetup([0]);
        File.Delete(appInfo);

        service.ClearAppInfo().Ok.Should().BeFalse();
        _stops.Should().Be(0);
    }

    // ── Steam 11.34+: the cache is the appcache\appinfo\ folder of shards ─────

    /// <summary>A <see cref="ClearSetup"/> moved to the new layout: one shard, and the legacy file only on request.</summary>
    private (LaunchOptionsService Service, string AppInfo, string Shards, string BackupDir) ShardSetup(
        bool keepLegacyFile = false)
    {
        var (service, appInfo, backupDir) = ClearSetup([1, 2, 3]);
        if (!keepLegacyFile) File.Delete(appInfo);
        string shards = Path.Combine(_dir, "appcache", "appinfo");
        Directory.CreateDirectory(shards);
        File.WriteAllBytes(Path.Combine(shards, "appinfo_00.vdf"), [4, 5, 6]);
        return (service, appInfo, shards, backupDir);
    }

    [Fact]
    public void Clearing_the_shard_folder_moves_it_whole_into_the_backup_folder()
    {
        var (service, _, shards, backupDir) = ShardSetup();
        _running = true;

        var result = service.ClearAppInfo();

        result.Ok.Should().BeTrue(result.Error);
        Directory.Exists(shards).Should().BeFalse();
        string backup = Directory.GetDirectories(backupDir, "appinfo-*").Single();
        File.ReadAllBytes(Path.Combine(backup, "appinfo_00.vdf")).Should().Equal([4, 5, 6]);
        _stops.Should().Be(1);
        _starts.Should().Be(1);
    }

    [Fact]
    public void Clearing_with_both_layouts_keeps_a_backup_of_each()
    {
        var (service, appInfo, shards, backupDir) = ShardSetup(keepLegacyFile: true);

        service.ClearAppInfo().Ok.Should().BeTrue();

        File.Exists(appInfo).Should().BeFalse();
        Directory.Exists(shards).Should().BeFalse();
        File.ReadAllBytes(Directory.GetFiles(backupDir, "appinfo-*.vdf").Single()).Should().Equal([1, 2, 3]);
        Directory.GetDirectories(backupDir, "appinfo-*").Should().ContainSingle();
    }

    [Fact]
    public void A_steam_that_will_not_close_leaves_the_shard_folder_untouched()
    {
        var (service, _, shards, backupDir) = ShardSetup();
        _running = true;
        _stopCloses = false;

        service.ClearAppInfo().Ok.Should().BeFalse();

        File.Exists(Path.Combine(shards, "appinfo_00.vdf")).Should().BeTrue();
        Directory.Exists(backupDir).Should().BeFalse();
    }

    [Fact]
    public void A_locked_shard_is_a_reported_failure_with_the_folder_intact()
    {
        var (service, _, shards, _) = ShardSetup();
        string shard = Path.Combine(shards, "appinfo_00.vdf");

        ApplyResult result;
        using (File.Open(shard, FileMode.Open, FileAccess.Read, FileShare.None))
            result = service.ClearAppInfo();

        result.Ok.Should().BeFalse();
        File.ReadAllBytes(shard).Should().Equal([4, 5, 6]);
    }

    [Fact]
    public void Pruning_keeps_the_newest_stamped_folder_and_leaves_unstamped_ones()
    {
        var (service, _, _, backupDir) = ShardSetup();
        string ancient = Directory.CreateDirectory(Path.Combine(backupDir, "appinfo-20200101-000000")).FullName;
        string stray = Directory.CreateDirectory(Path.Combine(backupDir, "appinfo-old")).FullName;
        File.WriteAllText(Path.Combine(ancient, "appinfo_00.vdf"), "ancient");

        service.ClearAppInfo().Ok.Should().BeTrue();

        Directory.Exists(ancient).Should().BeFalse();
        Directory.Exists(stray).Should().BeTrue("a name without a stamp is never pruned");
        Directory.GetDirectories(backupDir).Should().HaveCount(2);
    }

    [Fact]
    public void The_backup_stamp_is_gregorian_under_a_ui_language_with_another_calendar()
    {
        var (service, _, _, backupDir) = ShardSetup(keepLegacyFile: true);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("th-TH"); // Buddhist calendar: 2569
        try { service.ClearAppInfo().Ok.Should().BeTrue(); }
        finally { CultureInfo.CurrentCulture = culture; }

        string year = $"appinfo-{DateTime.UtcNow.ToLocalTime().Year.ToString(CultureInfo.InvariantCulture)}";
        Directory.GetFileSystemEntries(backupDir).Select(Path.GetFileName)
            .Should().HaveCount(2).And.OnlyContain(n => n!.StartsWith(year, StringComparison.Ordinal));
    }

    [Fact]
    public void The_editor_calls_the_shard_layout_unsupported_and_writes_nothing()
    {
        var (service, _, shards, backupDir) = ShardSetup();
        service.Stage(10, 1, [], [new LaunchOption { Executable = "game.exe" }]);
        _running = true;

        var apply = service.Reapply([10]);
        var restore = service.Restore([10]);

        apply.Error.Should().Be(Strings.Launch_UnsupportedLayout);
        restore.Error.Should().Be(Strings.Launch_UnsupportedLayout);
        service.Read(10).Should().BeNull();
        service.FindDrifted().Should().BeEmpty();
        _stops.Should().Be(0);
        Directory.GetFiles(Path.GetDirectoryName(shards)!).Should().BeEmpty();
        Directory.Exists(backupDir).Should().BeFalse();
    }

    [Fact]
    public async Task Opening_launch_options_on_the_shard_layout_says_the_format_is_unsupported()
    {
        var (service, _, _, _) = ShardSetup();
        var vm = new LaunchOptionsViewModel(service, new ToastService());

        await vm.LoadAsync(10, "Game");

        vm.Error.Should().Be(Strings.Launch_UnsupportedLayout);
    }

    // ── tools\ CLIs from the release archive ──────────────────────────────────

    /// <summary>The v1.5.1 archive's real shape: payload at the root, CLIs under <c>tools\</c> written with
    /// BACKSLASH separators, plus docs that must never be installed.</summary>
    private string Release(string prefix = "")
    {
        string zip = Path.Combine(_dir, "AmethystTool-v1.5.1.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (string name in new[]
                 {
                     "AmethystTool.dll", "amethysttool.toml", "dwmapi.dll", "xinput1_4.dll", "README.md",
                     @"tools\version_pin.exe", @"tools\pattern_migrate.exe", @"tools\unexpected.exe",
                 })
        {
            using var w = new StreamWriter(archive.CreateEntry(prefix + name).Open());
            w.Write("bytes of " + name);
        }
        return zip;
    }

    private string Extract(string zip)
    {
        string staged = Path.Combine(_dir, "staged");
        Directory.CreateDirectory(staged);
        ZipFile.ExtractToDirectory(zip, staged);
        AmethystToolService.FlattenStagedLayout(staged);
        return staged;
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"AmethystTool-v1.5.1\")] // a wrapping folder: the unwrap must bring tools\ up too
    public void The_allow_listed_clis_survive_extraction_and_land_in_the_tools_folder(string prefix)
    {
        string staged = Extract(Release(prefix));
        string toolsDir = Path.Combine(_dir, "state", "tools");

        var copied = AmethystToolService.InstallTools(staged, toolsDir);

        copied.Should().BeEquivalentTo("version_pin.exe", "pattern_migrate.exe");
        Directory.GetFiles(toolsDir).Select(Path.GetFileName)
            .Should().BeEquivalentTo("version_pin.exe", "pattern_migrate.exe");
        File.ReadAllText(Path.Combine(toolsDir, "version_pin.exe")).Should().Be(@"bytes of tools\version_pin.exe");
    }

    [Fact]
    public void The_payload_plan_is_unchanged_by_the_tools_folder()
    {
        string staged = Extract(Release());

        var plan = AmethystToolPlan.Create(Path.Combine(_dir, "steam"), staged,
            Directory.EnumerateFiles(staged, "*", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).OfType<string>(),
            new HashSet<string>(), DateTimeOffset.Now);

        plan.Rejected.Should().BeFalse();
        plan.Steps.Select(s => s.FileName).Should().BeEquivalentTo(AmethystToolPlan.PayloadFiles);
    }

    [Fact]
    public void A_release_without_tools_installs_no_clis_and_does_not_throw()
    {
        string staged = Path.Combine(_dir, "old-release");
        Directory.CreateDirectory(staged);
        string toolsDir = Path.Combine(_dir, "state", "tools");

        AmethystToolService.InstallTools(staged, toolsDir).Should().BeEmpty();
        Directory.Exists(toolsDir).Should().BeFalse();
    }

    [Fact]
    public void Engine_v1_5_4_asset_url_and_uppercase_digest_format_are_accepted_by_the_existing_gates()
    {
        const string url =
            "https://github.com/ArthurS357/BetterSteamTools-Amethyst/releases/download/v1.5.4/AmethystTool-v1.5.4.zip";
        const string handoffSha = "03F14B5F819463C436E0BEC012595827FF044ABF2005EF74B42E566221D968B8";

        GithubProxy.IsAssetUrlForRepo(url, AppConfig.AmethystToolOwner, AppConfig.AmethystToolRepo)
            .Should().BeTrue();
        AssetIntegrity.ParseDigest("sha256:" + handoffSha)
            .Should().Be(handoffSha.ToLowerInvariant());
    }

    // ── Engine v1.6.0 ─────────────────────────────────────────────────────────

    [Fact]
    public void Engine_v1_6_0_release_asset_passes_the_existing_gates()
    {
        // Taken from `gh release view v1.6.0 --repo ArthurS357/BetterSteamTools-Amethyst` on 2026-11-28.
        const string name = "AmethystTool-v1.6.0.zip";
        const string url =
            "https://github.com/ArthurS357/BetterSteamTools-Amethyst/releases/download/v1.6.0/AmethystTool-v1.6.0.zip";
        const string digest = "sha256:21f1430efa20411214a0d7fcb880a80b8c492c12becb45c4db24e48b28ee25e4";

        name.Should().StartWith(AppConfig.AmethystToolAssetPrefix).And.EndWith(".zip");
        GithubProxy.IsAssetUrlForRepo(url, AppConfig.AmethystToolOwner, AppConfig.AmethystToolRepo)
            .Should().BeTrue();
        AssetIntegrity.ParseDigest(digest)
            .Should().Be("21f1430efa20411214a0d7fcb880a80b8c492c12becb45c4db24e48b28ee25e4");
    }

    /// <summary>The v1.6.0 <c>[shadow]</c> table as amethysttool.example.toml ships it, comments trimmed.</summary>
    private const string V160 =
        "[compatibility]\r\n" +
        "denuvo_aliases = false\r\n" +
        "\r\n" +
        "[shadow]\r\n" +
        "# fingerprint recorder\r\n" +
        "record = true\r\n" +
        "\r\n" +
        "# Runtime pattern migration (v1.6.0).\r\n" +
        "auto_migrate = false # pre-v1.6.0 behaviour\r\n";

    [Fact]
    public void Toggling_denuvo_mode_leaves_the_v160_shadow_table_byte_for_byte()
    {
        string updated = AmethystToolConfig.SetDenuvoAliases(V160, true);

        updated.Should().Be(V160.Replace("denuvo_aliases = false", "denuvo_aliases = true"));
        AmethystToolConfig.ReadShadowRecord(updated).Should().BeTrue();
        AmethystToolConfig.ReadBool(updated, "shadow", "auto_migrate", defaultValue: true).Should().BeFalse();
    }

    [Fact]
    public void Setting_a_shadow_key_touches_only_that_line()
    {
        string updated = AmethystToolConfig.SetBool(V160, "shadow", "auto_migrate", enabled: true);

        updated.Should().Be(V160.Replace("auto_migrate = false", "auto_migrate = true"));
    }
}
