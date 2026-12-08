using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.9.5: the offline exchange between vaults. manifest-index.json carries verified metadata and never a key; a
/// read-only custom source is searched and installed only after the copy passes SHA-256 + the drop screen; a
/// folder import adds new games, promotes lua-only backups and never replaces one with manifests; and the
/// coverage check finds the installed games without a backup and packages them.
/// </summary>
public sealed class ManifestPackageExchangeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
    private readonly string _vault;
    private readonly string _key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public ManifestPackageExchangeTests()
    {
        _vault = Path.Combine(_dir, "vault");
        Directory.CreateDirectory(_vault);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    // ── Helpers ─────────────────────────────────────────────────────

    private string NewDir(params string[] parts)
    {
        string d = Path.Combine([_dir, .. parts]);
        Directory.CreateDirectory(d);
        return d;
    }

    private static string Id(long app) => app.ToString(CultureInfo.InvariantCulture);

    /// <summary>A real backup written by the store: complete (one depot with key + manifest) or lua-only.</summary>
    private void Backup(string vault, long app, bool complete, string? name = null)
    {
        string depotCache = NewDir("dc", Guid.NewGuid().ToString("N"), "depotcache");
        var lua = new StringBuilder($"addappid({app})\n");
        var required = new Dictionary<long, string>();
        if (complete)
        {
            long depot = app + 1;
            string gid = Id(app * 1000 + 7);
            lua.Append(CultureInfo.InvariantCulture, $"addappid({depot}, 1, \"{_key}\")\nsetManifestid({depot}, \"{gid}\", 0)\n");
            File.WriteAllBytes(Path.Combine(depotCache, $"{depot}_{gid}.manifest"),
                TestManifests.Build(depot, ulong.Parse(gid, CultureInfo.InvariantCulture), firstFilename: "f" + gid));
            required[depot] = gid;
        }
        var outcome = ManifestBackupStore.BackupGenerated(
            app, Encoding.UTF8.GetBytes(lua.ToString()), required, depotCache, vault, name ?? $"Game {app}");
        outcome.Failed.Should().BeFalse(outcome.Error);
    }

    private static string ZipOf(string vault, long app) => Path.Combine(vault, Id(app), $"{Id(app)}.zip");

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static void CopyTree(string from, string to)
    {
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
    }

    private static void WriteZip(string path, params (string Name, byte[] Bytes)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(bytes);
        }
    }

    private static JsonDocument ReadIndexJson(string root) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, ManifestIndexFile.FileName)));

    // ── 1. manifest-index.json export ───────────────────────────────

    [Fact]
    public void Export_writes_only_verified_backups_sorted_by_appid_with_the_exact_zip_sha()
    {
        Backup(_vault, 300, complete: true);
        Backup(_vault, 100, complete: false);
        Backup(_vault, 200, complete: true);
        Backup(_vault, 400, complete: true);
        File.AppendAllText(ZipOf(_vault, 400), "x"); // torn zip: fails the restore gate

        var export = ManifestPackageExchange.ExportIndex(_vault);

        export.Should().Be(new ManifestIndexExport(3, 1));
        using var doc = ReadIndexJson(_vault);
        doc.RootElement.GetProperty("schemaVersion").GetInt32().Should().Be(1);
        doc.RootElement.TryGetProperty("generatedAtUtc", out _).Should().BeTrue();
        var entries = doc.RootElement.GetProperty("entries").EnumerateArray().ToList();
        entries.Select(e => e.GetProperty("appId").GetInt64()).Should().Equal(100, 200, 300);
        foreach (var e in entries)
        {
            long app = e.GetProperty("appId").GetInt64();
            e.GetProperty("zipSha256").GetString().Should().Be(Sha(ZipOf(_vault, app)));
            e.GetProperty("zipSizeBytes").GetInt64().Should().Be(new FileInfo(ZipOf(_vault, app)).Length);
            e.GetProperty("zipFileName").GetString().Should().Be($"{app}/{app}.zip");
            e.GetProperty("gameName").GetString().Should().Be($"Game {app}");
        }
        entries.Select(e => e.GetProperty("kind").GetString()).Should().Equal("lua-only", "complete", "complete");
        entries.Select(e => e.GetProperty("depotCount").GetInt32()).Should().Equal(0, 1, 1);
    }

    [Fact]
    public void Export_never_carries_a_key_or_lua_text()
    {
        Backup(_vault, 500, complete: true);

        ManifestPackageExchange.ExportIndex(_vault);

        string json = File.ReadAllText(Path.Combine(_vault, ManifestIndexFile.FileName));
        json.Should().NotContainEquivalentOf(_key).And.NotContainEquivalentOf("DecryptionKey")
            .And.NotContainEquivalentOf("addappid").And.NotContainEquivalentOf("setManifestid");
        TestLogRedirect.ReadLog().Should().NotContainEquivalentOf(_key);
    }

    [Fact]
    public void Export_refuses_a_missing_vault_instead_of_writing_an_empty_index() =>
        FluentActions.Invoking(() => ManifestPackageExchange.ExportIndex(Path.Combine(_dir, "nope")))
            .Should().Throw<IOException>();

    [Theory]
    [InlineData("../evil.zip")]
    [InlineData("C:/Windows/evil.zip")]
    [InlineData("600/700.zip")]
    public void An_index_naming_a_non_canonical_zip_is_untrusted_as_a_whole(string zipFileName)
    {
        File.WriteAllText(Path.Combine(_vault, ManifestIndexFile.FileName), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            generatedAtUtc = DateTime.UtcNow,
            entries = new[] { new { appId = 600, gameName = "G", kind = "complete", depotCount = 1, zipFileName,
                zipSizeBytes = 1, zipSha256 = new string('a', 64), updatedAtUtc = DateTime.UtcNow } },
        }));

        ManifestPackageExchange.ReadIndex(_vault).Should().BeNull();
    }

    // ── 2. Custom source (BYOS) + local backup on the Add page ─────

    private string SharedSource()
    {
        string source = NewDir("byos");
        Backup(_vault, 1245620, complete: true, name: "Shared Quest");
        CopyTree(_vault, source);
        ManifestPackageExchange.ExportIndex(source);
        return source;
    }

    [Fact]
    public void The_offline_catalog_finds_by_name_and_by_appid_with_its_origin()
    {
        string source = SharedSource();
        Backup(_vault, 777001, complete: false, name: "Local Quest");

        var all = ManifestPackageExchange.ListLocalBackup(_vault, _ => null)
            .Concat(ManifestPackageExchange.ListCustomSource(source, _ => null)).ToList();

        var byName = ManifestPackageExchange.Search(all, "quest");
        byName.Select(h => (h.AppId, h.Origin)).Should().Equal(
            (777001, LocalPackageOrigin.LocalBackup), (1245620, LocalPackageOrigin.LocalBackup),
            (1245620, LocalPackageOrigin.CustomSource));
        byName[0].LuaOnly.Should().BeTrue();
        ManifestPackageExchange.Search(all, "1245620").Should().HaveCount(2)
            .And.OnlyContain(h => h.Name == "Shared Quest");
        ManifestPackageExchange.Search(all, "   ").Should().BeEmpty();

        var row = new LocalPackageRowViewModel(null!, byName[2]);
        row.OriginLabel.Should().Be(LuaToolsGui.Resources.Strings.Add_Local_Badge_Custom);
        new LocalPackageRowViewModel(null!, byName[0]).OriginLabel.Should().Be(LuaToolsGui.Resources.Strings.Add_Local_Badge_Backup);
    }

    [Fact]
    public void A_loose_zip_folder_without_index_is_listed_by_its_file_names()
    {
        string source = NewDir("loose");
        WriteZip(Path.Combine(source, "480.zip"), ("480.lua", "addappid(480)\n"u8.ToArray()));
        File.WriteAllText(Path.Combine(source, "notes.zip"), "x");

        ManifestPackageExchange.ListCustomSource(source, id => id == 480 ? "Spacewar" : null)
            .Should().ContainSingle().Which.Should().Be(
                new LocalPackageHit(480, "Spacewar", LocalPackageOrigin.CustomSource, LuaOnly: false, KindKnown: false),
                "a loose zip carries no metadata, so the Add page must not call it complete");
    }

    [Fact]
    public void A_custom_source_package_is_staged_only_when_its_copy_verifies()
    {
        string source = SharedSource();
        string staging = NewDir("staging");

        var staged = ManifestPackageExchange.StageCustomSource(1245620, source, staging);

        staged.Should().NotBeNull();
        using (staged!.Value.Pin) Sha(staged.Value.Path).Should().Be(Sha(ZipOf(source, 1245620)));
    }

    [Fact]
    public void A_custom_source_zip_whose_digest_was_tampered_with_is_refused()
    {
        string source = SharedSource();
        string index = Path.Combine(source, ManifestIndexFile.FileName);
        File.WriteAllText(index, File.ReadAllText(index).Replace(Sha(ZipOf(source, 1245620)), new string('0', 64)));

        ManifestPackageExchange.StageCustomSource(1245620, source, NewDir("staging")).Should().BeNull();
        Directory.GetFiles(Path.Combine(_dir, "staging")).Should().BeEmpty("a refused copy is deleted");
    }

    [Fact]
    public void A_custom_source_zip_changed_after_the_index_is_refused()
    {
        string source = SharedSource();
        File.AppendAllText(ZipOf(source, 1245620), "tampered");

        ManifestPackageExchange.StageCustomSource(1245620, source, NewDir("staging")).Should().BeNull();
    }

    [Fact]
    public void A_loose_custom_source_zip_with_an_executable_payload_is_refused()
    {
        string source = NewDir("loose");
        WriteZip(Path.Combine(source, "480.zip"), ("480.lua", "addappid(480)\n"u8.ToArray()), ("setup.exe", "MZ\x90\0"u8.ToArray()));
        WriteZip(Path.Combine(source, "481.zip"), ("481.lua", "addappid(481)\n"u8.ToArray()));

        ManifestPackageExchange.StageCustomSource(480, source, NewDir("staging")).Should().BeNull();
        var clean = ManifestPackageExchange.StageCustomSource(481, source, NewDir("staging2"));
        clean.Should().NotBeNull("a loose zip with no index is judged by the drop screen alone");
        clean!.Value.Pin.Dispose();
    }

    [Fact]
    public async Task The_service_installs_a_custom_source_package_in_one_click_and_never_writes_the_source()
    {
        string source = SharedSource();
        var before = Directory.GetFiles(source, "*", SearchOption.AllDirectories).ToDictionary(f => f, Sha);
        var (settings, service, steamRoot) = CreateService();
        settings.CustomSourceDirectory = source;

        var hit = service.SearchLocalPackages("shared").Should().ContainSingle().Subject;
        var result = await service.InstallLocalPackageAsync(hit);

        result.Ok.Should().BeTrue(result.Error);
        result.ManifestCount.Should().Be(1);
        File.Exists(Path.Combine(steamRoot, "config", "stplug-in", "1245620.lua")).Should().BeTrue();
        Directory.GetFiles(source, "*", SearchOption.AllDirectories).ToDictionary(f => f, Sha).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task The_service_refuses_a_tampered_custom_source_package_without_installing_anything()
    {
        string source = SharedSource();
        File.AppendAllText(ZipOf(source, 1245620), "tampered");
        var (settings, service, steamRoot) = CreateService();
        settings.CustomSourceDirectory = source;

        var result = await service.InstallLocalPackageAsync(new LocalPackageHit(1245620, "x", LocalPackageOrigin.CustomSource, false));

        result.Failure.Should().Be(ManifestBackupRestoreFailure.VerificationFailed);
        Directory.GetFiles(Path.Combine(steamRoot, "config", "stplug-in")).Should().BeEmpty();
    }

    [Fact]
    public void The_in_vault_badge_counts_only_the_users_own_vault_not_the_custom_source()
    {
        string source = NewDir("source");
        Backup(source, 1245620, complete: true, name: "Shared Quest"); // in both
        Backup(source, 888001, complete: true, name: "Source Only");
        ManifestPackageExchange.ExportIndex(source);
        Backup(_vault, 1245620, complete: true, name: "Shared Quest");
        Backup(_vault, 777001, complete: false, name: "Vault Only");
        var (settings, service, _) = CreateService();
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        settings.CustomSourceDirectory = source;

        service.SearchLocalPackages("888001").Should().ContainSingle("the source package is still installable");
        service.LocalPackageAppIds().Should().BeEquivalentTo([1245620L, 777001L]);
    }

    [Fact]
    public void A_custom_source_overlapping_the_vault_is_refused()
    {
        var (settings, service, _) = CreateService();
        settings.ManifestBackupFolder = _vault;

        service.IsAcceptableCustomSource(_vault).Should().BeFalse();
        service.IsAcceptableCustomSource(_dir).Should().BeFalse("a folder around the vault would read it back in");
        service.IsAcceptableCustomSource(Path.Combine(_dir, "missing")).Should().BeFalse();
        service.IsAcceptableCustomSource(NewDir("elsewhere")).Should().BeTrue();
        service.IsAcceptableCustomSource("relative\\path").Should().BeFalse();
    }

    // ── 3. Folder import ────────────────────────────────────────────

    [Fact]
    public void Import_adds_new_games_promotes_lua_only_keeps_complete_and_refuses_bad_zips()
    {
        // Source: a shared vault (10, 30) plus loose zips (50 good, 60 garbage, 70 with an executable).
        string other = NewDir("other");
        Backup(other, 10, complete: true);
        Backup(other, 30, complete: true, name: "Their 30");
        Backup(other, 50, complete: true);
        string source = NewDir("import");
        CopyTree(Path.Combine(other, "10"), Path.Combine(source, "10"));
        CopyTree(Path.Combine(other, "30"), Path.Combine(source, "30"));
        File.Copy(ZipOf(other, 50), Path.Combine(source, "50.zip"));
        File.WriteAllText(Path.Combine(source, "60.zip"), "not a zip");
        WriteZip(Path.Combine(source, "70.zip"), ("70.lua", "addappid(70)\n"u8.ToArray()), ("run.exe", "MZ"u8.ToArray()));

        Backup(_vault, 10, complete: false); // lua-only: promoted
        Backup(_vault, 30, complete: true, name: "Mine 30"); // complete: kept
        string kept = Sha(ZipOf(_vault, 30));

        var summary = ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None);

        summary.Should().Be(new ManifestImportSummary(Imported: 1, Promoted: 1, Existing: 1, Refused: 2));
        ManifestBackupStore.ReadMetadata(Path.Combine(_vault, "10"), 10)!.Manifests.Should().HaveCount(1);
        ManifestBackupStore.ReadMetadata(Path.Combine(_vault, "50"), 50)!.Manifests.Should().HaveCount(1);
        Sha(ZipOf(_vault, 30)).Should().Be(kept);
        ManifestBackupStore.ReadMetadata(Path.Combine(_vault, "30"), 30)!.Name.Should().Be("Mine 30");
        Directory.Exists(Path.Combine(_vault, "60")).Should().BeFalse();
        Directory.Exists(Path.Combine(_vault, "70")).Should().BeFalse();
        foreach (long app in new long[] { 10, 50 })
            ManifestVaultVerifier.VerifyGame(_vault, app).Health.Should().Be(ManifestVaultHealth.Healthy);
    }

    [Fact]
    public void Import_refuses_a_package_whose_shared_metadata_digest_does_not_match()
    {
        string other = NewDir("other");
        Backup(other, 10, complete: true);
        string source = NewDir("import");
        CopyTree(Path.Combine(other, "10"), Path.Combine(source, "10"));
        File.AppendAllText(Path.Combine(source, "10", "10.zip"), "x");

        ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None)
            .Should().Be(new ManifestImportSummary(0, 0, 0, 1));
        Directory.Exists(Path.Combine(_vault, "10")).Should().BeFalse();
    }

    [Fact]
    public void A_lua_only_package_never_overwrites_a_lua_only_backup()
    {
        string source = NewDir("import");
        WriteZip(Path.Combine(source, "10.zip"), ("10.lua", "addappid(10)\naddappid(99)\n"u8.ToArray()));
        Backup(_vault, 10, complete: false);
        string kept = Sha(ZipOf(_vault, 10));

        ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None)
            .Should().Be(new ManifestImportSummary(0, 0, 1, 0));
        Sha(ZipOf(_vault, 10)).Should().Be(kept);
    }

    [Fact]
    public void Importing_the_vault_into_itself_is_refused()
    {
        FluentActions.Invoking(() => ManifestPackageExchange.ImportFolder(_vault, _vault, _ => null, null, CancellationToken.None))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ManifestPackageExchange.ImportFolder(_dir, _vault, _ => null, null, CancellationToken.None))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task The_settings_page_reports_the_four_import_totals_inline()
    {
        string other = NewDir("other");
        Backup(other, 50, complete: true);
        string source = NewDir("import");
        File.Copy(ZipOf(other, 50), Path.Combine(source, "50.zip"));
        var (settings, service, _) = CreateService();
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        var vm = new ManifestBackupViewModel(settings, service);

        await vm.ImportFromAsync(_vault, CancellationToken.None);
        vm.Status.Should().Be(LuaToolsGui.Resources.Strings.Settings_ManifestBackup_ImportRefusedFolder);

        await vm.ImportFromAsync(source, CancellationToken.None);
        vm.Status.Should().Be(ManifestBackupViewModel.Describe(new ManifestImportSummary(1, 0, 0, 0)));
        vm.Status.Should().Contain("1").And.NotStartWith("Settings_");
    }

    // ── 4. Coverage of installed games + batch generation ──────────

    [Fact]
    public void Coverage_lists_installed_games_without_a_backup_in_appid_order() =>
        ManifestCoverage.From([30, 10, 20, 10], [20, 99]).Should().BeEquivalentTo(new ManifestCoverage(3, [10, 30]));

    [Fact]
    public async Task Verify_reports_the_missing_games_and_generate_packages_them()
    {
        var (settings, service, steamRoot) = CreateService();
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        Backup(_vault, 10, complete: true); // installed and backed up
        InstallGame(steamRoot, 10, 11, "111");
        InstallGame(steamRoot, 1245620, 1245621, "8394016352118216370");
        var vm = new ManifestBackupViewModel(settings, service);

        await vm.VerifyCommand.ExecuteAsync(null);

        vm.Missing.Should().Equal(1245620);
        vm.HasMissing.Should().BeTrue();
        vm.Status.Should().Contain(ManifestBackupViewModel.Describe(new ManifestCoverage(2, [1245620])));

        await vm.GenerateMissingCommand.ExecuteAsync(null);

        vm.Missing.Should().BeEmpty();
        vm.Status.Should().Be(string.Format(CultureInfo.CurrentCulture,
            LuaToolsGui.Resources.Strings.Settings_ManifestBackup_GenerateResult, 1, 0));
        ManifestVaultVerifier.VerifyGame(_vault, 1245620).Health.Should().Be(ManifestVaultHealth.Healthy);
        TestLogRedirect.ReadLog().Should().NotContainEquivalentOf(_key);
    }

    [Fact]
    public void Coverage_ignores_the_steamworks_redistributables() =>
        ManifestCoverage.From([228980, 10], [10]).Should().BeEquivalentTo(new ManifestCoverage(1, []));

    [Fact]
    public async Task Installed_redistributables_are_neither_counted_nor_packaged_but_a_real_game_still_is()
    {
        var (settings, service, steamRoot) = CreateService();
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        InstallGame(steamRoot, 228980, 228981, "228981007"); // appmanifest_228980.acf, no backup
        InstallGame(steamRoot, 1245620, 1245621, "8394016352118216370");
        var vm = new ManifestBackupViewModel(settings, service);

        await vm.VerifyCommand.ExecuteAsync(null);

        vm.Missing.Should().Equal(1245620);
        vm.Status.Should().Contain(ManifestBackupViewModel.Describe(new ManifestCoverage(1, [1245620])));
        TestLogRedirect.ReadLog().Should()
            .Contain("manifest backup: coverage: 1 of 1 installed game(s) without a backup: 1245620");

        await vm.GenerateMissingCommand.ExecuteAsync(null);

        vm.Missing.Should().BeEmpty();
        vm.Status.Should().Be(string.Format(CultureInfo.CurrentCulture,
            LuaToolsGui.Resources.Strings.Settings_ManifestBackup_GenerateResult, 1, 0));
        TestLogRedirect.ReadLog().Should().NotContain("local package for 228980");
    }

    [Fact]
    public async Task A_partial_library_read_with_only_the_redistributables_is_unknown_not_covered()
    {
        var (settings, service, steamRoot) = CreateService(); // no libraryfolders.vdf: the scan is flagged partial
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        InstallGame(steamRoot, 228980, 228981, "228981007");

        (await service.GetCoverageAsync(CancellationToken.None)).Should().BeNull();
    }

    private void InstallGame(string steamRoot, long app, long depot, string gid)
    {
        File.WriteAllText(Path.Combine(steamRoot, "steamapps", $"appmanifest_{app}.acf"), $$"""
            "AppState"
            {
                "appid"		"{{app}}"
                "name"		"Game {{app}}"
                "StateFlags"		"4"
                "installdir"		"Game {{app}}"
                "InstalledDepots"
                {
                    "{{depot}}"
                    {
                        "manifest"		"{{gid}}"
                        "size"		"1"
                    }
                }
            }
            """);
        File.WriteAllBytes(Path.Combine(steamRoot, "depotcache", $"{depot}_{gid}.manifest"),
            TestManifests.Build(depot, ulong.Parse(gid, CultureInfo.InvariantCulture), firstFilename: "g" + gid));
        // Only the last game's depot key: the earlier one in each test is never packaged.
        File.WriteAllText(Path.Combine(steamRoot, "config", "config.vdf"), $$"""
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
                                "{{depot}}"
                                {
                                    "DecryptionKey"		"{{_key}}"
                                }
                            }
                        }
                    }
                }
            }
            """);
    }

    private (SettingsService Settings, ManifestBackupService Service, string SteamRoot) CreateService()
    {
        string steamRoot = NewDir("steam");
        NewDir("steam", "steamapps");
        NewDir("steam", "depotcache");
        NewDir("steam", "config", "stplug-in");
        var settings = new SettingsService(NewDir("svc")) { SteamPathOverride = steamRoot };
        var steam = new SteamService(settings);
        var installer = new LuaInstaller(steam, settings, new CacheService(NewDir("svc-cache")),
            new LuaVault(() => steam.StPlugInDir, NewDir("svc-vault")));
        var appList = new SteamAppListCache(Path.Combine(_dir, "applist.json"), new System.Net.Http.HttpClientHandler());
        return (settings, new ManifestBackupService(settings, steam, installer, appList, new ToastService()), steamRoot);
    }

    // ── 5. 1.9.5 audit: auto-sync manifest-index.json, fail-closed import/source, overlap, catalog cache, UI commands ──

    [Fact]
    public void BackupOne_and_BackupGenerated_update_existing_manifest_index_atomically_without_leaking_keys()
    {
        Backup(_vault, 100, complete: false);
        ManifestPackageExchange.ExportIndex(_vault);

        // 1. Add game 200 via BackupOne (post-install path).
        string plug = NewDir("plug-one");
        string dc = NewDir("dc-one", "depotcache");
        File.WriteAllText(Path.Combine(plug, "200.lua"), $"addappid(200)\naddappid(201, 1, \"{_key}\")\nsetManifestid(201, \"201007\", 0)\n");
        File.WriteAllBytes(Path.Combine(dc, "201_201007.manifest"), TestManifests.Build(201, 201007, firstFilename: "b201"));
        ManifestBackupStore.BackupOne(200, plug, dc, _vault, "Game 200").Failed.Should().BeFalse();

        // 2. Promote game 100 (lua-only → complete) via SteamLocalPackageExporter (which writes via BackupGenerated).
        string steam = NewDir("steam-promote");
        NewDir("steam-promote", "steamapps");
        NewDir("steam-promote", "depotcache");
        NewDir("steam-promote", "config");
        InstallGame(steam, 100, 101, "101007");
        var exported = SteamLocalPackageExporter.Export(
            100,
            Path.Combine(steam, "steamapps", "appmanifest_100.acf"),
            Path.Combine(steam, "depotcache"),
            Path.Combine(steam, "config", "config.vdf"),
            null,
            _vault,
            "Game 100");
        exported.Ok.Should().BeTrue(exported.Failure.ToString());

        var idx = ManifestPackageExchange.ReadIndex(_vault);
        idx.Should().NotBeNull();
        idx!.Keys.Should().BeEquivalentTo([100L, 200L]);
        idx[100].Kind.Should().Be(ManifestIndexFile.KindComplete);
        idx[100].DepotCount.Should().Be(1);
        idx[100].ZipSha256.Should().Be(Sha(ZipOf(_vault, 100)));
        idx[200].Kind.Should().Be(ManifestIndexFile.KindComplete);
        idx[200].ZipSha256.Should().Be(Sha(ZipOf(_vault, 200)));

        // Another PC using _vault as a custom source can stage both updated/new packages against manifest-index.json.
        var staged100 = ManifestPackageExchange.StageCustomSource(100, _vault, NewDir("st1"));
        staged100.Should().NotBeNull();
        staged100!.Value.Pin.Dispose();
        var staged200 = ManifestPackageExchange.StageCustomSource(200, _vault, NewDir("st2"));
        staged200.Should().NotBeNull();
        staged200!.Value.Pin.Dispose();

        string indexText = File.ReadAllText(Path.Combine(_vault, ManifestIndexFile.FileName));
        indexText.Should().NotContainEquivalentOf(_key).And.NotContainEquivalentOf("DecryptionKey");
        TestLogRedirect.ReadLog().Should().NotContainEquivalentOf(_key);
    }

    [Fact]
    public void ImportFolder_updates_existing_manifest_index_for_imported_and_promoted_games()
    {
        Backup(_vault, 10, complete: false); // lua-only, will be promoted
        ManifestPackageExchange.ExportIndex(_vault);

        string other = NewDir("other-src");
        Backup(other, 10, complete: true);
        Backup(other, 20, complete: true);
        ManifestPackageExchange.ExportIndex(other);

        var summary = ManifestPackageExchange.ImportFolder(other, _vault, _ => null, null, CancellationToken.None);
        summary.Should().Be(new ManifestImportSummary(Imported: 1, Promoted: 1, Existing: 0, Refused: 0));

        var idx = ManifestPackageExchange.ReadIndex(_vault);
        idx.Should().NotBeNull();
        idx!.Keys.Should().BeEquivalentTo([10L, 20L]);
        idx[10].Kind.Should().Be(ManifestIndexFile.KindComplete);
        idx[10].ZipSha256.Should().Be(Sha(ZipOf(_vault, 10)));
        idx[20].ZipSha256.Should().Be(Sha(ZipOf(_vault, 20)));
    }

    [Fact]
    public void BackupAll_prunes_removed_games_from_existing_manifest_index_and_does_not_create_index_when_absent()
    {
        string noIndexVault = NewDir("vault-noindex");
        string plug = NewDir("plug-batch");
        string dc = NewDir("dc-batch", "depotcache");
        File.WriteAllText(Path.Combine(plug, "10.lua"), "addappid(10)\n");
        File.WriteAllText(Path.Combine(plug, "20.lua"), "addappid(20)\n");

        ManifestBackupStore.BackupAll(plug, dc, noIndexVault, id => $"Game {id}", null, CancellationToken.None);
        File.Exists(Path.Combine(noIndexVault, ManifestIndexFile.FileName))
            .Should().BeFalse("manifest-index.json is only created on explicit ExportIndex, never unsolicited");

        ManifestPackageExchange.ExportIndex(noIndexVault);
        File.Exists(Path.Combine(noIndexVault, ManifestIndexFile.FileName)).Should().BeTrue();

        // Remove game 20 from vault and steam, then run BackupAll → 20 must be pruned from manifest-index.json.
        Directory.Delete(Path.Combine(noIndexVault, "20"), recursive: true);
        File.Delete(Path.Combine(plug, "20.lua"));
        ManifestBackupStore.BackupAll(plug, dc, noIndexVault, id => $"Game {id}", null, CancellationToken.None);

        var idx = ManifestPackageExchange.ReadIndex(noIndexVault);
        idx.Should().NotBeNull();
        idx!.Keys.Should().Equal(10L);
        idx[10].ZipSha256.Should().Be(Sha(ZipOf(noIndexVault, 10)));
    }

    [Fact]
    public void Locked_manifest_index_does_not_fail_backup_and_logs_warning()
    {
        Backup(_vault, 100, complete: false);
        ManifestPackageExchange.ExportIndex(_vault);
        string indexPath = Path.Combine(_vault, ManifestIndexFile.FileName);
        byte[] originalBytes = File.ReadAllBytes(indexPath);

        using (new FileStream(indexPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            string dc = NewDir("dc-locked", "depotcache");
            var outcome = ManifestBackupStore.BackupGenerated(
                300, "addappid(300)\n"u8.ToArray(), new Dictionary<long, string>(), dc, _vault, "Game 300");
            outcome.Failed.Should().BeFalse(outcome.Error);
        }

        File.Exists(ZipOf(_vault, 300)).Should().BeTrue();
        ManifestBackupStore.ReadMetadata(Path.Combine(_vault, "300"), 300).Should().NotBeNull();
        File.ReadAllBytes(indexPath).Should().Equal(originalBytes, "the existing index must not be deleted on lock");
        TestLogRedirect.ReadLog().Should().Contain("WARN manifest backup: manifest-index.json not updated");
    }

    [Fact]
    public void Import_refuses_all_packages_and_ListCustomSource_returns_empty_when_manifest_index_is_corrupt()
    {
        string source = NewDir("corrupt-idx-src");
        WriteZip(Path.Combine(source, "50.zip"), ("50.lua", "addappid(50)\n"u8.ToArray()));
        File.WriteAllText(Path.Combine(source, ManifestIndexFile.FileName), "{ corrupt json");

        ManifestPackageExchange.ListCustomSource(source, _ => null).Should().BeEmpty();
        ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None)
            .Should().Be(new ManifestImportSummary(0, 0, 0, 1));
        Directory.Exists(Path.Combine(_vault, "50")).Should().BeFalse();
    }

    [Fact]
    public void Import_refuses_vault_folder_missing_metadata_json()
    {
        string source = NewDir("no-meta-src");
        WriteZip(Path.Combine(source, "10", "10.zip"), ("10.lua", "addappid(10)\n"u8.ToArray()));

        ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None)
            .Should().Be(new ManifestImportSummary(0, 0, 0, 1));
        Directory.Exists(Path.Combine(_vault, "10")).Should().BeFalse();
    }

    [Fact]
    public void Import_refuses_entry_whose_layout_disagrees_with_manifest_index()
    {
        string source = NewDir("mismatch-layout-src");
        WriteZip(Path.Combine(source, "10.zip"), ("10.lua", "addappid(10)\n"u8.ToArray()));
        string sha = Sha(Path.Combine(source, "10.zip"));
        File.WriteAllText(Path.Combine(source, ManifestIndexFile.FileName), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            generatedAtUtc = DateTime.UtcNow,
            entries = new[]
            {
                new
                {
                    appId = 10,
                    gameName = "G",
                    kind = "lua-only",
                    depotCount = 0,
                    zipFileName = "10/10.zip",
                    zipSizeBytes = new FileInfo(Path.Combine(source, "10.zip")).Length,
                    zipSha256 = sha,
                    updatedAtUtc = DateTime.UtcNow,
                }
            },
        }));

        ManifestPackageExchange.ImportFolder(source, _vault, _ => null, null, CancellationToken.None)
            .Should().Be(new ManifestImportSummary(0, 0, 0, 1));
        Directory.Exists(Path.Combine(_vault, "10")).Should().BeFalse();
    }

    [Theory]
    [InlineData("weird", 1, 100)]
    [InlineData("complete", -1, 100)]
    [InlineData("complete", 1, -5)]
    public void ReadIndex_rejects_invalid_kind_or_negative_counts(string kind, int depotCount, long zipSizeBytes)
    {
        string root = NewDir($"bad-idx-{Guid.NewGuid():N}");
        File.WriteAllText(Path.Combine(root, ManifestIndexFile.FileName), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            generatedAtUtc = DateTime.UtcNow,
            entries = new[]
            {
                new
                {
                    appId = 600,
                    gameName = "G",
                    kind,
                    depotCount,
                    zipFileName = "600/600.zip",
                    zipSizeBytes,
                    zipSha256 = new string('a', 64),
                    updatedAtUtc = DateTime.UtcNow,
                }
            },
        }));

        ManifestPackageExchange.ReadIndex(root).Should().BeNull();
    }

    [Fact]
    public void TrySetFolder_refuses_overlap_with_existing_custom_source_and_ClearCustomSource_tracks_state()
    {
        string other = NewDir("elsewhere-source");
        var (settings, service, _) = CreateService();
        var vm = new ManifestBackupViewModel(settings, service);

        vm.ClearCustomSourceCommand.CanExecute(null).Should().BeFalse();
        vm.TrySetCustomSource(other).Should().BeTrue();
        vm.ClearCustomSourceCommand.CanExecute(null).Should().BeTrue();

        vm.TrySetFolder(other).Should().BeFalse("backup vault cannot overlap the configured custom source");
        vm.FolderError.Should().NotBeNull();
        settings.ManifestBackupFolder.Should().BeNull();

        vm.ClearCustomSourceCommand.Execute(null);
        vm.ClearCustomSourceCommand.CanExecute(null).Should().BeFalse();
        vm.TrySetFolder(other).Should().BeTrue();
    }

    [Fact]
    public async Task Backup_invalidates_offline_catalog_cache()
    {
        var (settings, service, steamRoot) = CreateService();
        settings.ManifestBackupFolder = _vault;
        settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;

        service.SearchLocalPackages("LocalNew").Should().BeEmpty(); // warms 60 s cache

        File.WriteAllText(Path.Combine(steamRoot, "config", "stplug-in", "888001.lua"), "addappid(888001)\n");
        var summary = await service.BackupAllAsync(null, CancellationToken.None);
        summary.Should().NotBeNull();

        // Even before 60 s TTL expires, the catalog must reflect the newly backed-up appid.
        service.SearchLocalPackages("888001").Should().ContainSingle(h => h.AppId == 888001 && h.Origin == LocalPackageOrigin.LocalBackup);
    }
}
