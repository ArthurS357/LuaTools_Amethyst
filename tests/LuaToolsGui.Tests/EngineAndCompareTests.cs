using System.IO;
using System.Text;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>1.11.0 Feature 4: lua comparator (active vs preset / vault copy), engine [log] level writer and the
/// offline sandbox compatibility check.</summary>
public sealed class EngineAndCompareTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-engine111", Guid.NewGuid().ToString("N"));

    public EngineAndCompareTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string Active = """
        addappid(500)
        addappid(501, 1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") -- Main depot
        addappid(502, 1, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")
        addappid(510) -- Old DLC
        setManifestid(501, "111")
        setManifestid(502, "222")
        """;

    private const string Other = """
        addappid(500)
        addappid(501, 1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") -- Main depot
        addappid(503, 1, "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc") -- New depot
        addappid(511) -- New DLC
        setManifestid(501, "999")
        setManifestid(503, "333")
        """;

    [Fact]
    public void Compare_lists_added_and_removed_depots_dlcs_and_locked_manifests()
    {
        var rows = LuaCompare.Compare(LuaFileParser.ParseText(Active, 500), LuaFileParser.ParseText(Other, 500));

        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Depot, LuaCompareChange.Added, 503, "New depot", null));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Dlc, LuaCompareChange.Added, 511, "New DLC", null));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Depot, LuaCompareChange.Removed, 502, null, null));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Dlc, LuaCompareChange.Removed, 510, "Old DLC", null));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Pin, LuaCompareChange.Changed, 501, "Main depot", "111 → 999"));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Pin, LuaCompareChange.Added, 503, "New depot", "333"));
        rows.Should().ContainEquivalentOf(new LuaCompareRow(LuaCompareKind.Pin, LuaCompareChange.Removed, 502, null, "222"));
        rows.Should().HaveCount(7);
        LuaCompare.Compare(LuaFileParser.ParseText(Active, 500), LuaFileParser.ParseText(Active, 500)).Should().BeEmpty();
    }

    [Fact]
    public void Compare_view_model_summarizes_and_closes()
    {
        var vm = new LuaCompareViewModel();
        vm.Open("Older", Active, Other, 500);
        vm.IsOpen.Should().BeTrue();
        vm.Header.Should().Be(string.Format(Strings.Compare_Header, "Older"));
        vm.Summary.Should().Be(string.Format(Strings.Compare_Summary, 3, 3, 1));
        vm.Rows.Should().HaveCount(7);
        vm.Rows.Single(r => r.Row.Id == 511 && r.Row.Kind == LuaCompareKind.Dlc).IsAdded.Should().BeTrue();

        vm.Open("Same", Active, Active, 500);
        vm.IsIdentical.Should().BeTrue();
        vm.Summary.Should().Be(Strings.Compare_Identical);
        vm.CloseCommand.Execute(null);
        vm.IsOpen.Should().BeFalse();
    }

    private const string Toml = "# AmethystTool config\r\n[log]\r\nlevel = \"info\" # default\r\n\r\n[http]\r\nconnect_timeout = 5\r\n\r\n[cloud]\r\nenabled = false\r\n";

    [Fact]
    public void Log_level_edit_changes_one_line_and_refuses_anything_but_info_debug_trace()
    {
        AmethystToolConfig.ReadLogLevel(Toml).Should().Be("info");
        string updated = AmethystToolConfig.SetLogLevel(Toml, "trace");
        updated.Should().Be(Toml.Replace("level = \"info\"", "level = \"trace\""));
        AmethystToolConfig.ReadLogLevel(updated).Should().Be("trace");

        foreach (string bad in new[] { "warn", "error", "TRACE", "info\"\n[update]", "" })
            FluentActions.Invoking(() => AmethystToolConfig.SetLogLevel(Toml, bad)).Should().Throw<ArgumentOutOfRangeException>();

        string noLog = "[shadow]\nrecord = false\n";
        AmethystToolConfig.ReadLogLevel(noLog).Should().BeNull();
        AmethystToolConfig.SetLogLevel(noLog, "debug").Should().Be("[shadow]\nrecord = false\n\n[log]\nlevel = \"debug\"\n");
        FluentActions.Invoking(() => AmethystToolConfig.SetBool(Toml, "log", "level", true))
            .Should().Throw<ArgumentOutOfRangeException>("SetBool still writes only its own two sections");
    }

    [Fact]
    public async Task Log_level_write_keeps_bom_crlf_and_every_other_byte()
    {
        string path = Path.Combine(_dir, AmethystToolConfig.FileName);
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Toml)];
        File.WriteAllBytes(path, original);

        var (ok, error) = await AmethystToolService.SetLogLevelAsync(path, "debug", CancellationToken.None);

        ok.Should().BeTrue(error);
        File.ReadAllBytes(path).Should().Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Toml.Replace("\"info\"", "\"debug\""))]);

        var (refused, _) = await AmethystToolService.SetLogLevelAsync(path, "error", CancellationToken.None);
        refused.Should().BeFalse();
        var (missing, _) = await AmethystToolService.SetLogLevelAsync(Path.Combine(_dir, "none.toml"), "debug", CancellationToken.None);
        missing.Should().BeFalse("a missing config is never created");
        File.Exists(Path.Combine(_dir, "none.toml")).Should().BeFalse();
    }

    [Fact]
    public async Task Engine_tools_view_model_reads_writes_and_reports()
    {
        var fake = new FakeEngine { Level = "debug" };
        var vm = new EngineToolsViewModel(fake);
        vm.Load();
        vm.CanEditLogLevel.Should().BeTrue();
        vm.SelectedLogLevel.Should().Be("debug");
        fake.Writes.Should().BeEmpty("loading never writes");

        vm.SelectedLogLevel = "trace";
        await Task.Yield();
        fake.Writes.Should().Equal("trace");
        vm.LogLevelStatus.Should().Be(string.Format(Strings.Engine_LogLevel_Saved, "trace"));

        var none = new EngineToolsViewModel(new FakeEngine { HasConfig = false });
        none.Load();
        none.CanEditLogLevel.Should().BeFalse();
        none.LogLevelStatus.Should().Be(Strings.Engine_LogLevel_NoConfig);
    }

    [Fact]
    public async Task Engine_tools_shows_a_level_it_does_not_offer_as_the_file_has_it()
    {
        // Final audit 1.11.0: the engine also accepts warn/error; the selector used to claim "info".
        var fake = new FakeEngine { Level = "warn" };
        var vm = new EngineToolsViewModel(fake);
        vm.Load();

        vm.SelectedLogLevel.Should().BeNull("warn is not one of the offered levels");
        vm.LogLevelStatus.Should().Be("[log] level = \"warn\"");
        vm.CanEditLogLevel.Should().BeTrue();
        fake.Writes.Should().BeEmpty("loading never writes");

        vm.SelectedLogLevel = "debug";
        await Task.Yield();
        fake.Writes.Should().Equal("debug");

        var noKey = new EngineToolsViewModel(new FakeEngine { Level = null });
        noKey.Load();
        noKey.SelectedLogLevel.Should().Be("info", "no key means the engine default");
        noKey.LogLevelStatus.Should().BeNull();
    }

    [Fact]
    public async Task Engine_tools_reverts_selection_when_log_level_write_fails()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var fake = new FakeEngine
        {
            Level = "debug",
            WriteResult = (false, string.IsNullOrEmpty(profile) ? "locked" : Path.Combine(profile, "locked.toml")),
        };
        var vm = new EngineToolsViewModel(fake);
        vm.Load();

        vm.SelectedLogLevel = "trace";
        await Task.Yield();

        vm.LogLevelFailed.Should().BeTrue();
        vm.SelectedLogLevel.Should().Be("debug", "failed write must revert selection without re-triggering a write");
        fake.Writes.Should().Equal("trace");
        if (!string.IsNullOrEmpty(profile))
            vm.LogLevelStatus.Should().NotContainEquivalentOf(profile);
    }

    [Fact]
    public void Sandbox_check_reads_every_numeric_lua_offline_and_flags_the_ones_the_engine_refuses()
    {
        string plug = Path.Combine(_dir, "stplug-in");
        Directory.CreateDirectory(plug);
        File.WriteAllText(Path.Combine(plug, "600.lua"), "addappid(600)\n");
        File.WriteAllText(Path.Combine(plug, "601.lua"), "addappid(601)\nos.execute(\"calc\")\n");
        File.WriteAllText(Path.Combine(plug, "602.lua"), "addappid(602)\nhttp_get(\"x\")\n");
        File.WriteAllText(Path.Combine(plug, "manifest.lua"), "http_get(\"user owned\")\n");
        var before = Directory.GetFiles(plug).ToDictionary(f => f, File.ReadAllBytes);

        var items = SandboxCompatScan.Scan(plug);

        items.Select(i => i.AppId).Should().Equal(600, 601, 602);
        items.Single(i => i.AppId == 600).Ok.Should().BeTrue();
        items.Where(i => !i.Ok).Select(i => i.AppId).Should().Equal(601, 602);
        items.Where(i => !i.Ok).Should().OnlyContain(i => !string.IsNullOrEmpty(i.Reason));
        foreach (var (file, bytes) in before) File.ReadAllBytes(file).Should().Equal(bytes, "read-only");
        SandboxCompatScan.Scan(Path.Combine(_dir, "missing")).Should().BeEmpty();
    }

    private sealed class FakeEngine : AmethystToolService
    {
        public FakeEngine() : base(null!, null!, null!, null!, null!, null!) { }
        public bool HasConfig { get; init; } = true;
        public string? Level { get; init; }
        public (bool ok, string? error) WriteResult { get; init; } = (true, null);
        public List<string> Writes { get; } = [];

        public override (bool Record, bool AutoMigrate)? ReadShadowSettings() => HasConfig ? (false, true) : null;
        public override string? ReadLogLevel() => Level;
        public override Task<(bool ok, string? error)> SetLogLevelAsync(string level, CancellationToken ct = default)
        {
            Writes.Add(level);
            return Task.FromResult(WriteResult);
        }
    }
}
