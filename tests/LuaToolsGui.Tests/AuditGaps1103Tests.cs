using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.10.3: the last audit gaps (protocol App ID bounds, log masking, helper processes by full path, the legacy
/// Everyone URL reservation, two manifest directives, the Builds badge probe) and the no-em-dash rule for
/// user-facing text.
/// </summary>
public sealed class AuditGaps1103Tests : IDisposable
{
    private const string EmDash = "\u2014";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AuditGaps1103Tests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
    }

    [Theory]
    [InlineData("luatools://install/1", 1L)]
    [InlineData("luatools://install/4294967295", 4294967295L)]
    [InlineData("luatools://install/silent/400", 400L)]
    public void A_protocol_link_inside_the_App_ID_range_is_accepted(string url, long expected) =>
        ProtocolService.Parse(url).AppId.Should().Be(expected);

    [Theory]
    [InlineData("luatools://install/0")]
    [InlineData("luatools://install/4294967296")]
    [InlineData("luatools://install/-1")]
    [InlineData("luatools://install/+5")]
    [InlineData("luatools://install/99999999999999999999")]
    [InlineData("luatools://install/silent/0")]
    public void A_protocol_link_outside_the_App_ID_range_is_ignored(string url)
    {
        var parsed = ProtocolService.Parse(url);

        parsed.Action.Should().BeNull();
        parsed.AppId.Should().BeNull();
    }

    [Fact]
    public void Logs_mask_the_profile_folder_in_all_three_spellings()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        foreach (string spelling in new[] { profile, profile.Replace(@"\", @"\\"), profile.Replace('\\', '/') })
            LogSanitizer.SanitizePath($"at {spelling} end").Should().Be("at %USERPROFILE% end");
    }

    [Theory]
    [InlineData("X-LuaTools-Token: s3cr3tvalue")]
    [InlineData("\"DecryptionKey\": \"s3cr3tvalue\"")]
    [InlineData("\"DecryptionKey\"\t\t\"s3cr3tvalue\"")]
    public void Logs_mask_the_local_API_token_and_decryption_keys(string line) =>
        LogSanitizer.Sanitize(line).Should().NotContain("s3cr3tvalue");

    [Fact]
    public void Addtoken_and_seteticketurl_are_known_manifest_directives()
    {
        var result = LuaManifestValidator.Screen("addappid(400)\naddtoken(400, \"1\")\nseteticketurl(\"x\")\n");

        result.Rejected.Should().BeFalse();
        result.UnrecognizedLines.Should().Be(0);
    }

    [Theory]
    [InlineData("User: \\Everyone\n SDDL: D:(A;;GX;;;WD)", true)]
    [InlineData("SDDL: D:(A;;GX;;;S-1-1-0)", true)]
    [InlineData("SDDL: D:(A;;GX;;;S-1-5-21-1-2-3-1001)", false)]
    [InlineData("", false)]
    public void Only_a_reservation_open_to_Everyone_is_treated_as_legacy(string listing, bool legacy) =>
        HttpServerService.IsEveryoneReservation(listing).Should().Be(legacy);

    [Fact]
    public void The_legacy_reservation_is_deleted_by_System32_netsh()
    {
        var psi = HttpServerService.UrlAclRemoval(6767);

        psi.FileName.Should().Be(Path.Combine(Environment.SystemDirectory, "netsh.exe"));
        psi.WorkingDirectory.Should().Be(Environment.SystemDirectory);
        psi.Arguments.Should().Be("http delete urlacl url=http://127.0.0.1:6767/");
    }

    [Fact]
    public void Explorer_and_the_relaunch_shell_start_by_full_path()
    {
        var explorer = SteamService.ExplorerStartInfo("\"C:\\x\"");
        var relaunch = App.RelaunchStartInfo(@"C:\x\LuaTools.exe");

        explorer.FileName.Should().Be(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        relaunch.FileName.Should().Be(Path.Combine(Environment.SystemDirectory, "cmd.exe"));
        explorer.WorkingDirectory.Should().Be(Environment.SystemDirectory);
        relaunch.WorkingDirectory.Should().Be(Environment.SystemDirectory);
    }

    [Fact]
    public void A_game_with_no_saved_builds_is_not_hashed_for_its_badge()
    {
        string live = Path.Combine(_root, "stplug-in");
        Directory.CreateDirectory(live);
        var vault = new LuaVault(() => live, Path.Combine(_root, "vault"));
        File.WriteAllText(Path.Combine(live, "400.lua"), "addappid(400)");

        // Locked against reading: hashing it would fail, so an answer proves only its existence was asked.
        using (new FileStream(Path.Combine(live, "400.lua"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            BuildsViewModel.ProbeActiveLua(vault, 400, variantCount: 0).Should().Be(((string?)null, true));

        var (hash, hasLive) = BuildsViewModel.ProbeActiveLua(vault, 400, variantCount: 1);
        hash.Should().NotBeNullOrEmpty();
        hasLive.Should().BeTrue();
        BuildsViewModel.ProbeActiveLua(vault, 401, variantCount: 0).HasLive.Should().BeFalse();
    }

    [Fact]
    public void No_resource_or_release_text_carries_an_em_dash()
    {
        string root = RepoRoot();
        var resx = Directory.GetFiles(Path.Combine(root, "src", "LuaToolsGui", "Resources"), "Strings*.resx");
        resx.Should().HaveCount(30);
        foreach (string file in resx.Append(Path.Combine(root, "README.md")))
            File.ReadAllText(file).Should().NotContain(EmDash, Path.GetFileName(file));

        foreach (var entry in Changelog.Entries)
            string.Join(" ", entry.Highlights.Prepend(entry.Summary)).Should().NotContain(EmDash, entry.Version);

        // The one place the character itself is the subject (the encoding incident) quotes it as code.
        File.ReadAllText(Path.Combine(root, "docs", "CHANGELOG.md"))
            .Replace("`" + EmDash + "`", "", StringComparison.Ordinal)
            .Should().NotContain(EmDash);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }
}
