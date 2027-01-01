using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>AmethystTool v1.8.7 gives <c>seteticketurl</c> only to <c>manifest.lua</c>: in any other .lua the
/// call is an engine error, so the sandbox compatibility check flags it. The install screen is unchanged.</summary>
public class EticketUrlCompatTests
{
    private const string Call = "addappid(400)\nseteticketurl(\"https://example.com/eticket\")\n";

    [Theory]
    [InlineData(@"C:\Steam\config\stplug-in\manifest.lua")]
    [InlineData(@"D:\extra\MANIFEST.LUA")]
    public void Manifest_lua_may_call_seteticketurl(string path) =>
        LuaManifestValidator.ScreenForEngine(Call, path).Rejected.Should().BeFalse();

    [Theory]
    [InlineData("seteticketurl(\"u\")")]
    [InlineData("SetEticketUrl (\"u\")")]
    [InlineData("  SETETICKETURL\t(\"u\")")]
    [InlineData("seteticketurl\n(\"u\")")]
    [InlineData("seteticketurl\"u\"")]
    [InlineData("local f = seteticketurl f(\"u\")")]
    public void A_pack_that_uses_seteticketurl_is_flagged(string lua)
    {
        var result = LuaManifestValidator.ScreenForEngine("addappid(400)\n" + lua, "400.lua");

        result.Rejected.Should().BeTrue();
        result.Reason.Should().Contain("seteticketurl").And.Contain("manifest.lua");
    }

    [Theory]
    [InlineData("-- seteticketurl(\"u\")")]
    [InlineData("--[[\nseteticketurl(\"u\")\n]]")]
    [InlineData("addappid(1) -- seteticketurl")]
    [InlineData("local title = \"seteticketurl\"")]
    [InlineData("local my_seteticketurl = 1")]
    [InlineData("local x = cfg.seteticketurl")]
    public void A_mention_that_is_not_a_use_is_not_flagged(string lua) =>
        LuaManifestValidator.ScreenForEngine(lua, "400.lua").Rejected.Should().BeFalse();

    [Fact]
    public void The_install_screen_still_accepts_it() =>
        LuaManifestValidator.Screen(Call).Rejected.Should().BeFalse();

    [Fact]
    public void Scan_flags_the_installed_pack()
    {
        string dir = Path.Combine(Path.GetTempPath(), "luatools-eticket-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "400.lua"), Call);
            File.WriteAllText(Path.Combine(dir, "401.lua"), "addappid(401)\n");

            var items = SandboxCompatScan.Scan(dir);

            items.Should().ContainSingle(i => !i.Ok).Which.AppId.Should().Be(400);
            items.Should().ContainSingle(i => i.Ok).Which.AppId.Should().Be(401);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
