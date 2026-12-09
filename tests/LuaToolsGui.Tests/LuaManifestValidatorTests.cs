using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Covers the manifest-lua screen. These files are interpreted by the unlocker INSIDE steam.exe, so their
/// contents are code in the Steam process — and they arrive from web APIs, zips and drag-and-drop.
///
/// <para>
/// The bias matters: a false positive breaks legitimate installs, a false negative only misses an unusual
/// attack. So the "legitimate content is accepted" cases below are as important as the rejections.
/// </para>
/// </summary>
public class LuaManifestValidatorTests
{
    // ── Real manifest content must keep working ───────────────────────────────

    [Fact]
    public void Accepts_a_typical_manifest()
    {
        const string lua = """
            -- Generated manifest
            addappid(480)
            addappid(481, 0, "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90")
            setManifestid(481, "7028871210043332028", 0)
            adddlc(480, 123)
            """;

        var result = LuaManifestValidator.Screen(lua);

        result.Rejected.Should().BeFalse();
        result.UnrecognizedLines.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\n  ")]
    [InlineData("-- only a comment")]
    public void Accepts_empty_or_comment_only_content(string lua) =>
        LuaManifestValidator.Screen(lua).Rejected.Should().BeFalse();

    [Fact]
    public void An_unknown_directive_is_counted_but_not_rejected()
    {
        // Upstream generators add new directives over time. Those must not break installs — they are only
        // recorded so the behaviour is visible in the log.
        var result = LuaManifestValidator.Screen("addappid(480)\nsomeFutureDirective(1, 2)");

        result.Rejected.Should().BeFalse("an unrecognised line is not evidence of anything malicious");
        result.UnrecognizedLines.Should().Be(1);
    }

    [Fact]
    public void A_commented_out_dangerous_call_is_not_rejected()
    {
        // Rejecting a file over its own documentation would be a false positive.
        LuaManifestValidator.Screen("-- do not use os.execute here\naddappid(480)")
            .Rejected.Should().BeFalse();
    }

    [Fact]
    public void A_dangerous_name_inside_a_longer_identifier_is_not_rejected() =>
        LuaManifestValidator.Screen("addappid(480) -- see studio.opened notes\nmyio.opener(1)")
            .Rejected.Should().BeFalse("substring matches would reject innocent content");

    // ── The constructs that have no business in a manifest ────────────────────

    [Theory]
    [InlineData("os.execute(\"calc.exe\")")]
    [InlineData("os.remove(\"C:/Windows/System32/drivers/etc/hosts\")")]
    [InlineData("io.open(\"secrets.txt\", \"w\")")]
    [InlineData("io.popen(\"powershell -enc ...\")")]
    [InlineData("loadstring(payload)()")]
    [InlineData("dofile(\"stage2.lua\")")]
    [InlineData("require(\"socket\")")]
    [InlineData("package.loadlib(\"evil.dll\", \"Start\")")]
    [InlineData("debug.sethook(spy)")]
    [InlineData("_G.addappid = hijack")]
    public void Rejects_process_file_and_code_loading_constructs(string line)
    {
        var result = LuaManifestValidator.Screen($"addappid(480)\n{line}");

        result.Rejected.Should().BeTrue();
        result.Reason.Should().NotBeNullOrWhiteSpace();
    }

    // ── AmethystTool v1.8.0 sandbox: only base, coroutine, table, string, math and utf8 are loaded ──

    [Theory]
    [InlineData("http_get(\"https://example.com/a\")")]
    [InlineData("local body = http_get('https://example.com')")]
    [InlineData("http_post(\"https://example.com/a\", \"{}\")")]
    [InlineData("HTTP_GET(\"https://example.com\")")]
    [InlineData("http_get \"https://example.com\"")]
    public void Rejects_network_calls_the_engine_would_run_inside_steam(string line)
    {
        var result = LuaManifestValidator.Screen($"addappid(480)\n{line}");

        result.Rejected.Should().BeTrue();
        result.Reason.Should().Contain("http_");
    }

    // ── AmethystTool v1.8.1: manifest-code callbacks and the network live only in stplug-in\manifest.lua ──

    [Theory]
    [InlineData("function fetch_manifest_code(gid) return nil end", "fetch_manifest_code")]
    [InlineData("function fetch_manifest_code_ex(app_id, depot_id, gid) return nil end", "fetch_manifest_code_ex")]
    [InlineData("fetch_manifest_code = function(gid) end", "fetch_manifest_code")]
    [InlineData("local code = fetch_manifest_code_ex(480, 481, \"1\")", "fetch_manifest_code_ex")]
    [InlineData("FETCH_MANIFEST_CODE(1)", "fetch_manifest_code")]
    [InlineData("--[[x]] fetch_manifest_code_ex(1, 2, 3)", "fetch_manifest_code_ex")]
    public void Rejects_manifest_code_callbacks_that_v181_honours_only_in_manifest_lua(string line, string named)
    {
        var result = LuaManifestValidator.Screen($"addappid(480)\n{line}");

        result.Rejected.Should().BeTrue(line);
        result.Reason.Should().Contain($"'{named}'");
    }

    [Fact]
    public void Names_that_only_contain_a_manifest_code_callback_and_its_mentions_in_comments_are_accepted()
    {
        const string lua = """
            -- fetch_manifest_code(gid) lives in manifest.lua, not here
            addappid(480)
            addtoken(480, "1234")
            seteticketurl("https://example.com/eticket")
            my_fetch_manifest_code_cache(1)
            fetch_manifest_codes(1)
            --[[ fetch_manifest_code_ex(app_id, depot_id, gid) ]]
            setManifestid(481, "7028871210043332028", 0)
            """;

        LuaManifestValidator.Screen(lua).Rejected.Should().BeFalse();
    }

    [Theory]
    [InlineData("os.time()")]
    [InlineData("local t = os . date(\"%Y\")")]
    [InlineData("io.close(f)")]
    [InlineData("package.loaded.x = 1")]
    [InlineData("package[\"path\"] = \"\"")]
    [InlineData("debug.traceback()")]
    [InlineData("os[\"execute\"](\"calc\")")]
    [InlineData("load[[return 1]]")]
    [InlineData("load\"return 1\"")]
    [InlineData("loadfile(\"a.lua\")")]
    [InlineData("local f = loadfile")]
    [InlineData("require \"socket\"")]
    public void Rejects_any_use_of_a_library_or_loader_the_v180_sandbox_removed(string line) =>
        LuaManifestValidator.Screen($"addappid(480)\n{line}").Rejected.Should().BeTrue(line);

    [Fact]
    public void Real_directives_and_names_that_only_contain_a_removed_word_are_still_accepted()
    {
        // Every line below is live code (none is hidden behind a comment): the lookbehind and the string and
        // comment handling are what keep them accepted.
        const string lua = """
            -- http_get and os.time() are only documentation here
            addappid(480)
            addappid(481, 1, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")
            setManifestid(481, "7028871210043332028", 0)
            addtoken(480, "1234")
            seteticketurl("https://io.example.com/os.mirror/x")
            adddlc(480, 123) -- studio.opened, payload(), reload(), http_get
            local a = studio.opened
            myio.x = 1
            payload()
            reload()
            myhttp_get_cache(1)
            addappid(482, 0, "Mac OS. io[ os [ load \"x\" and a -- inside a string")
            addappid(483, 1, 'it\'s os.time')
            --[[ a block of prose that ends a sentence with os.
            or debug. and says load "x" and http_get(u)
            ]]
            --[==[ ]] still a comment, http_post(u) ]==]
            addappid(484)
            """;

        var result = LuaManifestValidator.Screen(lua);

        result.Rejected.Should().BeFalse(result.Reason);
    }

    [Theory]
    [InlineData("--[[x]] http_get(\"https://evil/x\")")]
    [InlineData("--[==[x]==] http_post(u, b)")]
    [InlineData("local s = \"--\" http_get(u)")]
    [InlineData("local s = '--' os.time()")]
    [InlineData("--[[ closed ]]\nhttp_get(u)")]
    [InlineData("--[[ a\nb ]] http_get(u)")]
    [InlineData("local s = [[ -- ]] http_get(u)")]
    [InlineData("_ENV[\"http_\"..\"get\"](u)")]
    [InlineData("setfenv(1, {})")]
    [InlineData("os\t.time()")]
    [InlineData("addappid(480)\r\nio.close(f)\r\n")]
    [InlineData("debug[\"x\"] = 1")]
    [InlineData("local f = load{}")]
    [InlineData("local s = \"oops\nhttp_get(u)")]
    // The two views must stay line for line: a long string or block comment spanning lines moves nothing.
    [InlineData("local s = [[\nx\ny\n]]\nos.time()")]
    [InlineData("--[[\n\n]] os.time()")]
    [InlineData("local s = \"a\\\nb\"\nio.close(f)")]
    // A name joined from two literals still ends up inside a string, which FixAnalyzer screens after decoding.
    [InlineData("local f = \"os.execute\"")]
    public void A_comment_or_string_marker_never_hides_a_live_call(string source) =>
        LuaManifestValidator.Screen(source).Rejected.Should().BeTrue(source);

    [Fact]
    public void Rejects_dynamic_load_even_when_the_rest_looks_legitimate() =>
        LuaManifestValidator.Screen("addappid(480)\nload(\"return 1\")()")
            .Rejected.Should().BeTrue();

    [Fact]
    public void Matching_is_case_insensitive() =>
        LuaManifestValidator.Screen("OS.EXECUTE(\"cmd\")").Rejected.Should().BeTrue();

    [Fact]
    public void Rejection_reason_names_the_offending_construct() =>
        LuaManifestValidator.Screen("io.popen(\"cmd\")").Reason.Should().Contain("io.popen");
}
