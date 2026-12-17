using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// <see cref="LuaVault.EnumerateLooseBuildLuas"/> reads stplug-in on the page-load path (BuildsViewModel.LoadCoreAsync,
/// reached from the async void BuildsView.OnLoaded). A folder that vanishes between Exists and the listing used to
/// throw DirectoryNotFoundException from the lazy listing and end the process (CI run 49966616605). Same rule as
/// LuaInstaller.EnumerateInstalled: a folder that cannot be listed is an empty one.
/// </summary>
public sealed class LuaVaultLooseEnumerationTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-loose-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EnumerateLooseBuildLuas_lists_build_named_luas_and_skips_the_rest()
    {
        string plug = Path.Combine(_root, "stplug-in");
        Directory.CreateDirectory(plug);
        File.WriteAllText(Path.Combine(plug, "400_123.lua"), "addappid(400)");
        File.WriteAllText(Path.Combine(plug, "400.lua"), "addappid(400)");        // live lua: not a loose build
        File.WriteAllText(Path.Combine(plug, "notes_abc.lua"), "-- not an appid"); // wrong shape
        var vault = new LuaVault(() => plug, Path.Combine(_root, "vault"));

        vault.EnumerateLooseBuildLuas().Select(b => (b.AppId, b.BuildId))
            .Should().Equal((400L, "123"));
    }

    [Fact]
    public void EnumerateLooseBuildLuas_and_HasStoredBuilds_read_a_folder_that_exists_but_cannot_be_listed_as_empty()
    {
        // A broken junction is the Exists-then-listing window held open: Exists sees the link, the listing finds no target.
        string target = Path.Combine(_root, "target");
        string link = Path.Combine(_root, "stplug-in");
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

            var vault = new LuaVault(() => link, Path.Combine(_root, "vault"));

            vault.EnumerateLooseBuildLuas().Should().BeEmpty();
            vault.HasStoredBuilds(400).Should().BeFalse();
            vault.AdoptLooseBuildLuasAndReport(400).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
        }
    }

    [Fact]
    public void EnumerateLooseBuildLuas_is_empty_when_the_folder_is_missing_or_unknown()
    {
        new LuaVault(() => null, Path.Combine(_root, "vault")).EnumerateLooseBuildLuas().Should().BeEmpty();
        new LuaVault(() => Path.Combine(_root, "gone"), Path.Combine(_root, "vault2")).EnumerateLooseBuildLuas().Should().BeEmpty();
    }
}
