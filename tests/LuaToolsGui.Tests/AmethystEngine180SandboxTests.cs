using System.IO;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// AmethystTool v1.8.0 contract. Its Lua sandbox loads only base, coroutine, table, string, math and utf8:
/// a script that touches os, io, package, debug, require, load, dofile or loadfile fails in the engine, so no
/// lua the GUI writes may use them. The GUI never writes [cloud] or [[inject]] into amethysttool.toml (v1.8.1
/// ships [cloud] disabled and no [[inject]]). v1.8.1 keeps the sandbox and gives the network and the
/// manifest-code callbacks only to the user's own stplug-in\manifest.lua, which the GUI never touches.
/// v1.8.3 (Lua 5.5.0) also removes collectgarbage and xpcall, refuses __gc and __close in setmetatable, drops an
/// addappid key that is not 64 hex digits and reads no [update] table; the GUI's screen and writers follow.
/// </summary>
public sealed partial class AmethystEngine180SandboxTests
{
    // An index into a removed table (os.x, _G.io.x, package["x"]) or a call to a removed function, with or
    // without parentheses (require "x", load[[...]]). A bare reference (local o = os) is not caught: the
    // allow-list below is what pins the generator's output.
    [GeneratedRegex(@"(?<![\w:])(?:(?:os|io|package|debug)\s*[.\[]|(?:require|load|loadstring|dofile|loadfile)\s*[(""'\[{])",
        RegexOptions.CultureInvariant)]
    private static partial Regex RemovedApi();

    [GeneratedRegex(@"^(?:--.*|addappid\(\d+(?:, 1, ""[0-9a-f]{64}"")?\)|setManifestid\(\d+, ""\d+"", 0\))$",
        RegexOptions.CultureInvariant)]
    private static partial Regex EngineLine();

    private const string Key = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("os.time()", true)]
    [InlineData("local t = os . time ( )", true)]
    [InlineData("io.open('x')", true)]
    [InlineData("require(\"socket\")", true)]
    [InlineData("load (s)", true)]
    [InlineData("dofile('a.lua')", true)]
    [InlineData("debug.getinfo(1)", true)]
    [InlineData("package[\"path\"]", true)]
    [InlineData("_G.os.time()", true)]
    [InlineData("require \"socket\"", true)]
    [InlineData("load[[return 1]]", true)]
    [InlineData("setManifestid(1, \"2\", 0)", false)]
    [InlineData("-- studio.opened, payload(), reload()", false)]
    public void The_guard_itself_tells_removed_apis_from_engine_calls(string line, bool removed)
    {
        RemovedApi().IsMatch(line).Should().Be(removed, line);
    }

    [Fact]
    public void Generated_package_lua_uses_only_engine_calls_the_v180_sandbox_keeps()
    {
        InstalledDepot[] depots =
        [
            new(1245621, "7059372066914733000", null),
            new(1245622, "1234567890123456789", 2000001),
            new(1245623, "9876543210987654321", 2000002),
        ];
        var keys = depots.ToDictionary(static d => d.DepotId, static _ => Key);

        string lua = SteamLocalPackageExporter.BuildLua(1245620, depots, keys);

        string[] lines = lua.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().NotBeEmpty();
        lines.Should().OnlyContain(l => !RemovedApi().IsMatch(l), "the v1.8.0 sandbox has no os/io/package/debug/require/load/dofile/loadfile");
        lines.Should().OnlyContain(l => EngineLine().IsMatch(l), "the generator writes only comments, addappid and setManifestid");
    }

    [Fact]
    public void Completing_a_lua_only_backup_generates_engine_calls_and_carries_the_old_lines_verbatim()
    {
        string[] carried = ["addtoken(2000003, \"1234\")", "-- setManifestid(1245699, \"1\", 0)"];

        string lua = SteamLocalPackageExporter.BuildLua(1245620, [new(1245621, "7059372066914733000", null)],
            new Dictionary<long, string> { [1245621] = Key }, carried);

        string[] lines = lua.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int kept = Array.FindIndex(lines, static l => l.StartsWith("-- Kept from", StringComparison.Ordinal));
        kept.Should().BePositive();
        lines[..kept].Should().OnlyContain(l => EngineLine().IsMatch(l) && !RemovedApi().IsMatch(l));
        lines[(kept + 1)..].Should().Equal(carried, "the user's own lines are carried as they were, never rewritten");
    }

    [Fact]
    public void Manifest_lua_the_v181_engine_trusts_is_never_parsed_or_listed_as_a_game()
    {
        // v1.8.1 gives http_get/http_post and fetch_manifest_code* only to stplug-in\manifest.lua. Every write
        // path names its file <appid>.lua from the numeric appid, and every scan skips other names, so that
        // file stays the user's: it is never listed, backed up, replaced or removed as a game.
        LuaInstaller.AppIdFromFileName("manifest.lua").Should().BeNull();
        LuaInstaller.AppIdFromFileName("MANIFEST.LUA").Should().BeNull();
        LuaInstaller.AppIdFromFileName("manifest.zip").Should().BeNull();

        string dir = Path.Combine(Path.GetTempPath(), "luatools-v181-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "manifest.lua"), "function fetch_manifest_code(gid) return nil end\n");
            File.WriteAllText(Path.Combine(dir, "480.lua"), "addappid(480)\n");

            LuaInstaller.EnumerateInstalled(dir).Select(static g => g.AppId).Should().Equal(480L);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnumerateInstalled_reads_a_folder_that_exists_but_cannot_be_listed_as_empty()
    {
        // Final audit 1.11.0: stplug-in vanishing between Exists and the listing threw DirectoryNotFoundException
        // out of BuildsView.OnLoaded (async void) and ended the process. A broken junction is that window, held open:
        // Exists sees the link, the listing finds no target.
        string root = Path.Combine(Path.GetTempPath(), "luatools-enum-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(root, "target");
        string link = Path.Combine(root, "stplug-in");
        Directory.CreateDirectory(target);
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using (var mklink = System.Diagnostics.Process.Start(start)!)
            {
                mklink.WaitForExit(10_000).Should().BeTrue();
                mklink.ExitCode.Should().Be(0, "a junction needs no elevation");
            }
            Directory.Delete(target);
            Directory.Exists(link).Should().BeTrue("the precondition: Exists passes on the broken junction");

            LuaInstaller.EnumerateInstalled(link).Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(root, recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }

    [Fact]
    public void Gui_never_writes_cloud_or_inject_sections_into_amethysttool_toml()
    {
        // The only sections the GUI edits are the carried switches, and the one writer refuses any other.
        new[] { AmethystToolConfig.Section, AmethystToolConfig.ShadowSection }
            .Should().BeEquivalentTo(["compatibility", "shadow"]);
        // update: read by no v1.8.3 build. http: its timeouts (0..600000 ms) are the payload's, clamped by the engine.
        foreach (string section in new[] { "cloud", "inject", "Cloud", "update", "http", "lua" })
            FluentActions.Invoking(() => AmethystToolConfig.SetBool("[compatibility]\n", section, "enabled", true))
                .Should().Throw<ArgumentOutOfRangeException>(section);

        string src = Path.Combine(RepoRoot(), "src", "LuaToolsGui");
        foreach (string file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
                     .Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                                        || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                                        || f.EndsWith(".resx", StringComparison.OrdinalIgnoreCase))
                     .Where(static f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                                        // The release notes say these are never written; that is history text, not a write.
                                        && !f.EndsWith(Path.Combine("Resources", "Changelog.cs"), StringComparison.OrdinalIgnoreCase)))
        {
            string text = File.ReadAllText(file);
            text.Should().NotContain("[cloud]", file).And.NotContain("[[inject]]", file).And.NotContain("[update]", file);
        }
    }

    [Fact]
    public void Switches_the_gui_writes_leave_the_engine_sections_and_timeouts_byte_for_byte()
    {
        const string toml =
            "[http]\r\ntimeout_recv_ms = 10000\r\n\r\n[compatibility]\r\ndenuvo_aliases = false\r\n\r\n[shadow]\r\nrecord = false\r\n";

        string written = AmethystToolConfig.SetBool(
            AmethystToolConfig.SetDenuvoAliases(toml, true), AmethystToolConfig.ShadowSection, "record", true);

        written.Should().Be(
            "[http]\r\ntimeout_recv_ms = 10000\r\n\r\n[compatibility]\r\ndenuvo_aliases = true\r\n\r\n[shadow]\r\nrecord = true\r\n");
    }

    // ── v1.8.3 sandbox (Lua 5.5.0) ──

    [Theory]
    [InlineData("collectgarbage(\"stop\")", "collectgarbage")]
    [InlineData("local gc = collectgarbage", "collectgarbage")]
    [InlineData("xpcall(f, print)", "xpcall")]
    [InlineData("local x = xpcall", "xpcall")]
    [InlineData("setmetatable({}, { __gc = function() end })", "setmetatable")]
    [InlineData("local mt = { __gc = function() while true do end end }", "__gc")]
    [InlineData("local mt = { __close = function() end }", "__close")]
    [InlineData("mt.__close = f", "__close")]
    public void Manifest_screen_refuses_what_the_v183_sandbox_removed_or_refuses(string line, string named)
    {
        var result = LuaManifestValidator.Screen($"addappid(480)\n{line}");

        result.Rejected.Should().BeTrue(line);
        result.Reason.Should().Contain($"'{named}'");
    }

    [Theory]
    [InlineData("addappid(481, 1, \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789ABCDEF\")", 0)]
    [InlineData("addappid(481, 1, '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef')", 0)]
    [InlineData("addappid(481)", 0)]
    [InlineData("addappid(481, 1)", 0)]
    [InlineData("addappid(481, 1, \"0123456789abcdef0123456789abcdef\")", 1)]
    [InlineData("addappid(481, 1, \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg\")", 1)]
    [InlineData("addappid(481, 1, \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0\")", 1)]
    [InlineData("addappid(481, 1, \"\")", 1)]
    [InlineData("addappid(481, 1, \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef')", 1)]
    public void Addappid_key_that_v183_would_drop_is_flagged_not_rejected(string line, int flagged)
    {
        // v1.8.3 adds the depot without a key that is not exactly 64 hex digits, so the install still goes ahead.
        var result = LuaManifestValidator.Screen($"addappid(480)\n{line}");

        result.Rejected.Should().BeFalse(line);
        result.UnrecognizedLines.Should().Be(flagged, line);
    }

    [Theory]
    [InlineData("my__gc_cache(1)")]
    [InlineData("xpcall_count(1)")]
    [InlineData("__closed(1)")]
    [InlineData("-- xpcall, __gc and __close are gone in v1.8.3")]
    [InlineData("--[[ collectgarbage() ]]")]
    public void Longer_names_and_comments_that_mention_the_v183_removals_are_accepted(string line)
    {
        LuaManifestValidator.Screen($"addappid(480)\n{line}").Rejected.Should().BeFalse(line);
    }

    [Fact]
    public void Generated_package_lua_keys_are_exactly_what_v183_stores()
    {
        string lua = SteamLocalPackageExporter.BuildLua(1245620, [new(1245621, "7059372066914733000", null)],
            new Dictionary<long, string> { [1245621] = Key });

        var result = LuaManifestValidator.Screen(lua);
        result.Rejected.Should().BeFalse();
        result.UnrecognizedLines.Should().Be(0, "every key the generator writes is 64 hex digits");
    }
}
