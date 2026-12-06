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
        foreach (string section in new[] { "cloud", "inject", "Cloud" })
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
            text.Should().NotContain("[cloud]", file).And.NotContain("[[inject]]", file);
        }
    }
}
