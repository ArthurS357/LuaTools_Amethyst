using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Living next to the engine: the live lua it may be holding open, and the <c>amethysttool.toml</c> its parser
/// (toml++) rejects whole when a table or key is defined twice.
/// </summary>
public class EngineInteropTests : IDisposable
{
    private const long AppId = 386940;

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
    private readonly string _plugIn;
    private readonly LuaVault _vault;

    public EngineInteropTests()
    {
        _plugIn = Path.Combine(_tmp, "stplug-in");
        Directory.CreateDirectory(_plugIn);
        _vault = new LuaVault(() => _plugIn, Path.Combine(_tmp, "luavault"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch (IOException) { /* best effort */ }
        GC.SuppressFinalize(this);
    }

    private string Live => Path.Combine(_plugIn, $"{AppId}.lua");

    // ── The live lua, held open the way engine v1.8.4 holds it (no FILE_SHARE_DELETE) ──

    private FileStream HoldLive() => new(Live, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    private static Thread ReleaseSoon(FileStream held)
    {
        var thread = new Thread(() => { Thread.Sleep(60); held.Dispose(); });
        thread.Start();
        return thread;
    }

    [Fact]
    public void Saving_the_live_lua_waits_out_a_brief_hold()
    {
        File.WriteAllText(Live, "addappid(1)");
        var release = ReleaseSoon(HoldLive());

        bool ok = _vault.WriteLive(AppId, "addappid(2)");
        release.Join();

        ok.Should().BeTrue();
        File.ReadAllText(Live).Should().Be("addappid(2)");
    }

    [Fact]
    public void Switching_variants_waits_out_a_brief_hold()
    {
        File.WriteAllText(Live, "addappid(1)");
        var other = _vault.SaveText(AppId, "addappid(2)", "other")!;
        var release = ReleaseSoon(HoldLive());

        bool ok = _vault.Apply(AppId, other);
        release.Join();

        ok.Should().BeTrue();
        File.ReadAllText(Live).Should().Be("addappid(2)");
    }

    [Fact]
    public void A_live_lua_that_stays_held_is_reported_and_left_whole()
    {
        File.WriteAllText(Live, "addappid(1)");
        using (HoldLive())
            _vault.WriteLive(AppId, "addappid(2)").Should().BeFalse();

        File.ReadAllText(Live).Should().Be("addappid(1)", "there is no in-place fallback");
        Directory.GetFiles(_plugIn).Should().Equal(Live);
    }

    [Fact]
    public void A_real_permission_error_still_comes_out_after_the_retries()
    {
        File.WriteAllText(Live, "addappid(1)");
        File.SetAttributes(Live, FileAttributes.ReadOnly);
        try
        {
            _vault.WriteLive(AppId, "addappid(2)").Should().BeFalse();

            File.ReadAllText(Live).Should().Be("addappid(1)");
            Directory.GetFiles(_plugIn).Should().Equal(Live);
        }
        finally
        {
            File.SetAttributes(Live, FileAttributes.Normal);
        }
    }

    // ── One table, one key, however the file spells them ──

    [Theory]
    [InlineData("[\"shadow\"]\nrecord = false\n", "[\"shadow\"]\nrecord = true\n")]
    [InlineData("['shadow'] # mine\nrecord = false\n", "['shadow'] # mine\nrecord = true\n")]
    [InlineData("[shadow]\n\"record\" = false\n", "[shadow]\n\"record\" = true\n")]
    [InlineData("\"shadow\".record = false\n", "\"shadow\".record = true\n")]
    [InlineData("[shadow]\n'record' = false\n", "[shadow]\n'record' = true\n")]
    [InlineData("'shadow'.'record' = false\n", "'shadow'.'record' = true\n")]
    public void A_quoted_name_is_the_same_table_or_key_not_a_second_one(string toml, string expected)
    {
        AmethystToolConfig.ReadValue(toml, "shadow", "record").Should().Be("false");
        AmethystToolConfig.SetBool(toml, "shadow", "record", true).Should().Be(expected);
    }

    [Theory]
    // Nothing real to reuse: the commented table stays a comment and one real one is appended.
    [InlineData("# [shadow]\n# record = false\n", "# [shadow]\n# record = false\n\n[shadow]\nrecord = true\n")]
    [InlineData("  #[\"shadow\"]\n", "  #[\"shadow\"]\n\n[shadow]\nrecord = true\n")]
    // A real table after the commented one: that is the one edited.
    [InlineData("# [shadow]\n[shadow]\n# record = true\nrecord = false\n", "# [shadow]\n[shadow]\n# record = true\nrecord = true\n")]
    // A commented header inside a table does not end it.
    [InlineData("[shadow]\n# [log]\nrecord = false\n", "[shadow]\n# [log]\nrecord = true\n")]
    public void A_commented_header_is_not_a_table(string toml, string expected) =>
        AmethystToolConfig.SetBool(toml, "shadow", "record", true).Should().Be(expected);

    [Theory]
    [InlineData("[[shadow]]\nx = 1\n")]
    [InlineData("\"shadow\" = { record = false }\n")]
    public void A_table_that_cannot_take_a_header_is_refused(string toml) =>
        FluentActions.Invoking(() => AmethystToolConfig.SetBool(toml, "shadow", "record", true))
            .Should().Throw<FormatException>();

    [Fact]
    public void Rewriting_again_and_again_never_adds_a_second_header()
    {
        const string original = "# mine\n[log]\nlevel = \"debug\" # why\n\n[manifest]\nurl = \"wudrm\"\n\n[cache]\n";
        string toml = original;

        for (int i = 0; i < 3; i++)
        {
            toml = AmethystToolConfig.SetLogLevel(toml, "info");
            toml = AmethystToolConfig.SetBool(toml, "shadow", "record", i % 2 == 0);
            toml = AmethystToolConfig.SetBool(toml, "compatibility", "denuvo_aliases", true);
            toml = AmethystToolConfig.SetCarried(toml, "manifest", "failover", "false");
        }

        toml.Should().Be(
            "# mine\n[log]\nlevel = \"info\" # why\n\n[manifest]\nurl = \"wudrm\"\nfailover = false\n\n[cache]\n" +
            "\n[shadow]\nrecord = true\n\n[compatibility]\ndenuvo_aliases = true\n");
    }

    [Fact]
    public void A_multi_line_array_is_read_and_replaced_whole()
    {
        const string toml = "[remote]\nurl_template = [\n  \"https://a/#x\", # ] not the end\n  \"https://b\",\n] # tail\n[log]\n";

        string? value = AmethystToolConfig.ReadValue(toml, "remote", "url_template");

        value.Should().Be("[\n  \"https://a/#x\", # ] not the end\n  \"https://b\",\n]");
        AmethystToolConfig.SetCarried(toml, "remote", "url_template", "\"c\"")
            .Should().Be("[remote]\nurl_template = \"c\" # tail\n[log]\n");
    }

    [Theory]
    [InlineData("[lua]\npaths = [\"a\",\n")]          // array never closed
    [InlineData("[lua]\npaths = \"a\n")]              // string never closed
    [InlineData("[lua]\npaths = D:/x\n")]             // a bare word would break the new file
    public void A_broken_value_is_not_carried(string toml) =>
        AmethystToolConfig.ReadCarried(toml, "lua", "paths", null).Should().BeNull();
}
