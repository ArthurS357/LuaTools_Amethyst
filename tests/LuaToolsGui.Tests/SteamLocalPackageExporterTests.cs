using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.9.4: the local package generator. A game Steam has installed is packaged from its appmanifest, depotcache and
/// config.vdf into the manifest backup, in the exact shape the restore gate accepts; anything missing writes nothing;
/// and the depot keys never reach the log or a message.
/// </summary>
public sealed class SteamLocalPackageExporterTests : IDisposable
{
    private const long App = 1245620;
    private const long BaseDepot = 1245621;
    private const long DlcApp = 2778580;
    private const long DlcDepot = 2778581;
    private const string BaseGid = "8394016352118216370";
    private const string DlcGid = "5263374452934110112";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
    private readonly string _steamRoot;
    private readonly string _dest;
    // Fresh random keys per test: if either text ever shows up in the log, it came from this test.
    private readonly string _baseKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    private readonly string _dlcKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public SteamLocalPackageExporterTests()
    {
        _steamRoot = Path.Combine(_dir, "steam");
        _dest = Path.Combine(_dir, "backup");
        Directory.CreateDirectory(Path.Combine(_steamRoot, "steamapps"));
        Directory.CreateDirectory(StPlugIn);
        Directory.CreateDirectory(DepotCache);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private string DepotCache => Path.Combine(_steamRoot, "depotcache");
    private string AcfPath => Path.Combine(_steamRoot, "steamapps", $"appmanifest_{App}.acf");
    private string ConfigVdf => Path.Combine(_steamRoot, "config", "config.vdf");
    private string StPlugIn => Path.Combine(_steamRoot, "config", "stplug-in");
    private string InstalledLua => Path.Combine(StPlugIn, $"{App}.lua");
    private string AppDir => Path.Combine(_dest, App.ToString(CultureInfo.InvariantCulture));

    private void WriteAcf() => File.WriteAllText(AcfPath, $$"""
        "AppState"
        {
            "appid"		"{{App}}"
            "name"		"Test Game"
            "StateFlags"		"4"
            "installdir"		"Test Game"
            "InstalledDepots"
            {
                "{{BaseDepot}}"
                {
                    "manifest"		"{{BaseGid}}"
                    "size"		"1234"
                }
                "{{DlcDepot}}"
                {
                    "manifest"		"{{DlcGid}}"
                    "size"		"55"
                    "dlcappid"		"{{DlcApp}}"
                }
            }
        }
        """);

    private void WriteConfig(bool withDlcKey = true)
    {
        string dlc = withDlcKey ? $$"""
            "{{DlcDepot}}"
            {
                "DecryptionKey"		"{{_dlcKey}}"
            }
            """ : "";
        File.WriteAllText(ConfigVdf, $$"""
        "InstallConfigStore"
        {
            "Software"
            {
                "Valve"
                {
                    "Steam"
                    {
                        "depots"
                        {
                            "{{BaseDepot}}"
                            {
                                "DecryptionKey"		"{{_baseKey}}"
                            }
                            {{dlc}}
                        }
                    }
                }
            }
        }
        """);
    }

    private void WriteManifest(long depot, string gid) =>
        File.WriteAllBytes(Path.Combine(DepotCache, $"{depot}_{gid}.manifest"),
            TestManifests.Build(depot, ulong.Parse(gid, CultureInfo.InvariantCulture), firstFilename: "data" + gid));

    private void WriteInstalledGame(bool withDlcKey = true, bool withDlcManifest = true)
    {
        WriteAcf();
        WriteConfig(withDlcKey);
        WriteManifest(BaseDepot, BaseGid);
        if (withDlcManifest) WriteManifest(DlcDepot, DlcGid);
    }

    private LocalPackageResult Export() =>
        SteamLocalPackageExporter.Export(App, AcfPath, DepotCache, ConfigVdf, InstalledLua, _dest, "Test Game");

    /// <summary>The generated package as the restore gate hands it back: its entries, its parsed lua and its text.</summary>
    private (List<string> Entries, LuaContents Lua, string Text) Restored()
    {
        var staged = ManifestBackupStore.StageVerifiedRestore(App, _dest, Path.Combine(_dir, "staging"));
        staged.Should().NotBeNull("the package must pass the restore gate");
        using (staged!.Value.Pin)
        using (var zip = new ZipArchive(staged.Value.Pin, ZipArchiveMode.Read, leaveOpen: true))
        using (var reader = new StreamReader(zip.GetEntry($"{App}.lua")!.Open()))
        {
            string text = reader.ReadToEnd();
            return ([.. zip.Entries.Select(static e => e.FullName)], LuaFileParser.ParseText(text, App), text);
        }
    }

    // ── Success ─────────────────────────────────────────────────────

    [Fact]
    public void An_installed_game_becomes_a_backup_the_restore_gate_accepts()
    {
        WriteInstalledGame();

        var result = Export();

        result.Should().Be(new LocalPackageResult(LocalPackageFailure.None, DepotCount: 2));
        File.Exists(Path.Combine(AppDir, ManifestBackupStore.MetadataFileName)).Should().BeTrue();

        // The same gate a restore runs: SHA-256 vs metadata.json, flat entries, whole manifests, screened lua.
        var staged = ManifestBackupStore.StageVerifiedRestore(App, _dest, Path.Combine(_dir, "staging"));
        staged.Should().NotBeNull("a generated package must restore like any other backup");
        using (staged!.Value.Pin)
        using (var zip = new ZipArchive(staged.Value.Pin, ZipArchiveMode.Read, leaveOpen: true))
        {
            zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(
                $"{App}.lua", $"{BaseDepot}_{BaseGid}.manifest", $"{DlcDepot}_{DlcGid}.manifest");

            using var reader = new StreamReader(zip.GetEntry($"{App}.lua")!.Open());
            var lua = LuaFileParser.ParseText(reader.ReadToEnd(), App);
            lua.Entries.Select(e => e.Id).Should().Contain([App, DlcApp, BaseDepot, DlcDepot]);
            lua.Entries.Single(e => e.Id == BaseDepot).Key.Should().Be(_baseKey);
            lua.ActivePins.Should().Contain(BaseDepot, BaseGid).And.Contain(DlcDepot, DlcGid);
        }
    }

    [Fact]
    public void The_index_lists_the_generated_package()
    {
        WriteInstalledGame();

        Export().Ok.Should().BeTrue();

        ManifestBackupStore.LoadOrScanIndex(_dest).Games.Should().ContainSingle(g => g.AppId == App && g.ManifestCount == 2);
    }

    // ── Fail-closed ─────────────────────────────────────────────────

    [Fact]
    public void A_missing_manifest_writes_nothing()
    {
        WriteInstalledGame(withDlcManifest: false);

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.MissingManifest, DepotId: DlcDepot));
        Directory.Exists(AppDir).Should().BeFalse("no partial package");
    }

    [Fact]
    public void A_damaged_manifest_counts_as_missing()
    {
        WriteInstalledGame();
        File.WriteAllBytes(Path.Combine(DepotCache, $"{DlcDepot}_{DlcGid}.manifest"), [1, 2, 3]);

        Export().Failure.Should().Be(LocalPackageFailure.MissingManifest);
        Directory.Exists(AppDir).Should().BeFalse();
    }

    [Fact]
    public void A_missing_key_writes_nothing()
    {
        WriteInstalledGame(withDlcKey: false);

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.MissingKey, DepotId: DlcDepot));
        Directory.Exists(AppDir).Should().BeFalse("no partial package");
    }

    [Fact]
    public void No_appmanifest_or_no_depots_is_not_installed()
    {
        WriteConfig();
        SteamLocalPackageExporter.Export(App, null, DepotCache, ConfigVdf, InstalledLua, _dest, null).Failure
            .Should().Be(LocalPackageFailure.NotInstalled);

        File.WriteAllText(AcfPath, "\"AppState\" { \"appid\" \"1245620\" \"InstalledDepots\" { } }");
        Export().Failure.Should().Be(LocalPackageFailure.NotInstalled);
        Directory.Exists(_dest).Should().BeFalse();
    }

    [Fact]
    public void A_different_existing_backup_is_kept_and_the_same_one_is_accepted()
    {
        WriteInstalledGame();
        Export().Ok.Should().BeTrue();
        Export().Ok.Should().BeTrue("regenerating the same package is not a conflict");
        string metadata = Path.Combine(AppDir, ManifestBackupStore.MetadataFileName);
        byte[] zipBefore = File.ReadAllBytes(Path.Combine(AppDir, $"{App}.zip"));
        string metaBefore = File.ReadAllText(metadata);

        // Any other lua for the game (here: a new key) must not replace what the backup already holds.
        File.WriteAllText(ConfigVdf, File.ReadAllText(ConfigVdf).Replace(_baseKey, new string('a', 64), StringComparison.Ordinal));

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.ExistingBackup));
        File.ReadAllBytes(Path.Combine(AppDir, $"{App}.zip")).Should().Equal(zipBefore);
        File.ReadAllText(metadata).Should().Be(metaBefore);
    }

    // ── Second key source: the installed stplug-in lua ──────────────

    [Fact]
    public void A_key_config_vdf_lacks_comes_from_the_installed_lua_and_config_vdf_still_wins()
    {
        WriteInstalledGame(withDlcKey: false);
        string otherBaseKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(InstalledLua,
            $"addappid({App})\naddappid({BaseDepot}, 1, \"{otherBaseKey}\")\naddappid({DlcDepot}, 1, \"{_dlcKey}\") -- DLC\n");

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.None, DepotCount: 2));

        var (entries, lua, _) = Restored();
        entries.Should().Contain($"{DlcDepot}_{DlcGid}.manifest");
        lua.Entries.Single(e => e.Id == DlcDepot).Key.Should().Be(_dlcKey, "config.vdf had none, the lua fills the gap");
        lua.Entries.Single(e => e.Id == BaseDepot).Key.Should().Be(_baseKey, "config.vdf stays the first source");
        TestLogRedirect.ReadLog().Should().NotContainEquivalentOf(_dlcKey).And.NotContainEquivalentOf(otherBaseKey);
    }

    [Theory]
    [InlineData("-- addappid({0}, 1, \"{1}\")")]     // commented out
    [InlineData("addappid({0}, 1, \"{1}zz\")")]      // not 64 hex
    [InlineData("addappid({0}, 1, \"0123\")")]       // too short
    [InlineData("addappid({0})")]                    // no key at all
    public void A_commented_or_malformed_lua_key_is_no_key(string line)
    {
        WriteInstalledGame(withDlcKey: false);
        File.WriteAllText(InstalledLua, string.Format(CultureInfo.InvariantCulture, line, DlcDepot, _dlcKey));

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.MissingKey, DepotId: DlcDepot));
        Directory.Exists(_dest).Should().BeFalse("nothing is written");
    }

    // ── Completing a lua-only backup ────────────────────────────────

    /// <summary>The usual lua-only backup: the stplug-in lua backed up before Steam downloaded any manifest.</summary>
    private void BackUpLuaOnly(string lua)
    {
        File.WriteAllText(InstalledLua, lua);
        ManifestBackupStore.BackupOne(App, StPlugIn, DepotCache, _dest, "Test Game").Failed.Should().BeFalse();
        ManifestBackupStore.ReadMetadata(AppDir, App)!.EffectiveHasManifests.Should().BeFalse();
    }

    [Fact]
    public void A_lua_only_backup_is_completed_and_keeps_everything_its_lua_unlocked()
    {
        const long OtherDlc = 3333330, OtherDepot = 4444441, OffDepot = 4444442;
        string otherKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        string offKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        string staleKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        string[] kept =
        [
            "-- from the Discord pack",
            $"addtoken({App}, \"1234567890\")",
            $"addappid({OtherDlc})",
            $"addappid({OtherDepot}, 1, \"{otherKey}\") -- Extra depot",
            $"setManifestid({OtherDepot}, \"999\", 0)",
            $"-- addappid({OffDepot}, 1, \"{offKey}\")",
        ];
        BackUpLuaOnly(string.Join("\r\n", [
            $"addappid({App})", .. kept,
            // About installed depots: superseded by this PC's key and pin, even in a form the parser misses.
            $"addappid({BaseDepot}, 1, \"{staleKey}\");", $"setManifestid({BaseDepot}, \"111\", 0)", $"-- setManifestid({DlcDepot}, \"222\", 0)",
        ]) + "\r\n");
        WriteInstalledGame();

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.None, DepotCount: 2));

        var (entries, lua, text) = Restored();
        entries.Should().BeEquivalentTo($"{App}.lua", $"{BaseDepot}_{BaseGid}.manifest", $"{DlcDepot}_{DlcGid}.manifest");
        text.Split('\n').Should().Contain(kept, "every line about an id this PC did not install is kept verbatim");
        text.Should().NotContain(staleKey).And.NotContain("\"111\"").And.NotContain("\"222\"").And.NotContain("\r");
        lua.Entries.Single(e => e.Id == BaseDepot).Key.Should().Be(_baseKey);
        lua.ActivePins.Should().Contain(BaseDepot, BaseGid).And.Contain(DlcDepot, DlcGid).And.Contain(OtherDepot, "999");
        lua.DisabledEntries.Should().ContainSingle(e => e.Id == OffDepot);
        ManifestBackupStore.ReadMetadata(AppDir, App)!.EffectiveManifestCount.Should().Be(2);
        ManifestBackupStore.LoadOrScanIndex(_dest).Games.Should().ContainSingle(g => g.AppId == App && g.ManifestCount == 2);
        TestLogRedirect.ReadLog().Should().NotContainEquivalentOf(otherKey).And.NotContainEquivalentOf(offKey)
            .And.NotContainEquivalentOf(staleKey);

        // Exporting again over its own promotion is the same package, not "another backup".
        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.None, DepotCount: 2));
        Restored().Text.Should().Be(text);
    }

    [Fact]
    public void A_lua_only_backup_with_a_line_that_cannot_be_split_is_kept()
    {
        BackUpLuaOnly($"addappid({App})\naddappid({BaseDepot}, 1, \"{new string('b', 64)}\") addappid(3333330)\n");
        byte[] zipBefore = File.ReadAllBytes(Path.Combine(AppDir, $"{App}.zip"));
        WriteInstalledGame();

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.ExistingBackup));
        File.ReadAllBytes(Path.Combine(AppDir, $"{App}.zip")).Should().Equal(zipBefore);
    }

    [Fact]
    public void A_lua_only_backup_that_does_not_verify_is_kept()
    {
        BackUpLuaOnly($"addappid({App})\naddappid(3333330)\n");
        string zip = Path.Combine(AppDir, $"{App}.zip");
        byte[] tampered = File.ReadAllBytes(zip);
        tampered[^1] ^= 0xFF;
        File.WriteAllBytes(zip, tampered);
        WriteInstalledGame();

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.ExistingBackup));
        File.ReadAllBytes(zip).Should().Equal(tampered);
    }

    [Fact]
    public void A_pinned_manifest_gone_before_the_write_commits_nothing()
    {
        // Steam replaced the manifest after Export checked it: the store itself must refuse the partial package.
        WriteManifest(BaseDepot, BaseGid);
        byte[] lua = System.Text.Encoding.UTF8.GetBytes(
            $"addappid({App})\naddappid({BaseDepot}, 1, \"{_baseKey}\")\nsetManifestid({BaseDepot}, \"{BaseGid}\", 0)\n" +
            $"addappid({DlcDepot}, 1, \"{_dlcKey}\")\nsetManifestid({DlcDepot}, \"{DlcGid}\", 0)\n");

        var outcome = ManifestBackupStore.BackupGenerated(App, lua,
            new Dictionary<long, string> { [BaseDepot] = BaseGid, [DlcDepot] = DlcGid }, DepotCache, _dest, null);

        outcome.Failed.Should().BeTrue();
        Directory.Exists(AppDir).Should().BeFalse("no partial package");
    }

    [Fact]
    public void An_unreadable_config_vdf_is_a_steam_problem_not_a_missing_key()
    {
        WriteAcf();
        WriteManifest(BaseDepot, BaseGid);
        WriteManifest(DlcDepot, DlcGid);

        Export().Should().Be(new LocalPackageResult(LocalPackageFailure.SteamNotFound));
        Directory.Exists(_dest).Should().BeFalse();
    }

    [Theory]
    [InlineData("\"AppState\" { \"InstalledDepots\" { \"1245621\" { \"size\" \"1\" } } }")]        // no manifest id
    [InlineData("\"AppState\" { \"InstalledDepots\" { \"1245621\" { \"manifest\" \"12ab\" } } }")] // not digits
    [InlineData("\"AppState\" { \"InstalledDepots\" { \"x\" { \"manifest\" \"1\" } } }")]          // not a depot id
    [InlineData("\"AppState\" { \"InstalledDepots\" { \"1245621\" \"1\" } }")]                      // not a section
    public void A_malformed_installed_depot_refuses_the_whole_game(string acf) =>
        SteamLocalPackageExporter.ParseInstalledDepots(acf).Should().BeNull("skipping it would package a partial game");

    [Fact]
    public void Steam_files_are_only_read()
    {
        WriteInstalledGame();
        var before = Directory.GetFiles(_steamRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, f => (File.GetLastWriteTimeUtc(f), new FileInfo(f).Length));

        Export().Ok.Should().BeTrue();

        Directory.GetFiles(_steamRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, f => (File.GetLastWriteTimeUtc(f), new FileInfo(f).Length))
            .Should().BeEquivalentTo(before);
    }

    // ── Keys never leak ─────────────────────────────────────────────

    [Fact]
    public async Task The_service_logs_and_reports_without_any_key()
    {
        WriteInstalledGame(withDlcKey: false);
        var (settings, service) = CreateService();
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        settings.ManifestBackupFolder = _dest;

        var refused = await service.ExportLocalPackageAsync(App);
        WriteConfig();
        var saved = await service.ExportLocalPackageAsync(App);

        refused.Failure.Should().Be(LocalPackageFailure.MissingKey);
        saved.Ok.Should().BeTrue();
        string log = TestLogRedirect.ReadLog();
        log.Should().Contain($"local package for {App}");
        log.Should().NotContainEquivalentOf(_baseKey).And.NotContainEquivalentOf(_dlcKey);
        foreach (var r in new[] { refused, saved, new LocalPackageResult(LocalPackageFailure.WriteFailed) })
            ManageViewModel.LocalPackageMessage(r).Should().NotContainEquivalentOf(_baseKey).And.NotContainEquivalentOf(_dlcKey);
    }

    [Fact]
    public async Task The_service_does_nothing_while_the_backup_is_off()
    {
        WriteInstalledGame();
        var (_, service) = CreateService();

        (await service.ExportLocalPackageAsync(App)).Failure.Should().Be(LocalPackageFailure.BackupDisabled);
        Directory.Exists(_dest).Should().BeFalse();
    }

    [Theory]
    [InlineData(LocalPackageFailure.None)]
    [InlineData(LocalPackageFailure.BackupDisabled)]
    [InlineData(LocalPackageFailure.SteamNotFound)]
    [InlineData(LocalPackageFailure.NotInstalled)]
    [InlineData(LocalPackageFailure.MissingManifest)]
    [InlineData(LocalPackageFailure.MissingKey)]
    [InlineData(LocalPackageFailure.ExistingBackup)]
    [InlineData(LocalPackageFailure.WriteFailed)]
    public void Every_outcome_has_its_own_localized_message(LocalPackageFailure failure)
    {
        string text = ManageViewModel.LocalPackageMessage(new LocalPackageResult(failure, DepotCount: 2, DepotId: 77));

        text.Should().NotBeNullOrWhiteSpace().And.NotStartWith("Manage_");
        if (failure is LocalPackageFailure.MissingManifest or LocalPackageFailure.MissingKey) text.Should().Contain("77");
    }

    private (SettingsService Settings, ManifestBackupService Service) CreateService()
    {
        var settings = new SettingsService(Path.Combine(_dir, "svc")) { SteamPathOverride = _steamRoot };
        var steam = new SteamService(settings);
        var installer = new LuaInstaller(steam, settings, new CacheService(Path.Combine(_dir, "svc-cache")),
            new LuaVault(() => steam.StPlugInDir, Path.Combine(_dir, "svc-vault")));
        var appList = new SteamAppListCache(Path.Combine(_dir, "applist.json"), new System.Net.Http.HttpClientHandler());
        return (settings, new ManifestBackupService(settings, steam, installer, appList, new ToastService()));
    }
}
