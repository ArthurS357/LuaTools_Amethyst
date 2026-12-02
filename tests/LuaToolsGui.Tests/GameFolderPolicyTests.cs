using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class GameFolderPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-game-folder-policy-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void TryValidateGameFolder_AcceptsValidExistingDirectoryInsideSteamappsCommon()
    {
        string gameDir = Path.Combine(_root, "SteamLibrary", "steamapps", "common", "Portal 2");
        Directory.CreateDirectory(gameDir);

        bool ok = GameFolderPolicy.TryValidateGameFolder(gameDir + Path.DirectorySeparatorChar, out string canonical);

        ok.Should().BeTrue();
        canonical.Should().Be(Path.GetFullPath(gameDir));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"steamapps\common\Portal")]
    [InlineData(@"\\server\share\steamapps\common\Portal")]
    [InlineData(@"\\?\C:\Steam\steamapps\common\Portal")]
    [InlineData(@"https://example.com/steamapps/common/Portal")]
    [InlineData(@"file:///C:/Steam/steamapps/common/Portal")]
    [InlineData(@"C:\Steam\steamapps\common\Portal""")]
    [InlineData(@"C:\Steam\steamapps\common")]
    [InlineData(@"C:\Steam\steamapps\common2\Portal")]
    [InlineData(@"C:\Steam\steamapps\common\Portal:hidden")]
    [InlineData(@"C:\Steam\steamapps\common\Port*al")]
    [InlineData(@"C:\Steam\steamapps\common\Por?tal")]
    [InlineData(@"C:\Steam\steamapps\common\<Portal>")]
    [InlineData(@"C:\Steam\steamapps\common\CON")]
    [InlineData(@"C:\Steam\steamapps\common\nul.txt")]
    [InlineData(@"C:\Steam\steamapps\common\Portal\aux")]
    [InlineData(@"C:\Steam\steamapps\common\COM1")]
    [InlineData(@"C:\Steam\steamapps\common\lpt9.dat")]
    [InlineData(@"C:\Steam\steamapps\common\Portal\..\..\common\Other")]
    [InlineData(@"C:\Steam\steamapps\common\.\Portal")]
    public void TryValidateGameFolder_RejectsUnsafeOrNonLocalPaths(string? candidate)
    {
        bool ok = GameFolderPolicy.TryValidateGameFolder(candidate, out string canonical, _ => true);

        ok.Should().BeFalse();
        canonical.Should().BeEmpty();
    }

    [Theory]
    [InlineData("CONSOLE")]
    [InlineData("COM10")]
    [InlineData("Nullpo")]
    [InlineData("Auxiliary Game")]
    public void TryValidateGameFolder_AcceptsNamesThatOnlyStartLikeReservedDevices(string installDir)
    {
        string candidate = $@"C:\Steam\steamapps\common\{installDir}";

        GameFolderPolicy.TryValidateGameFolder(candidate, out string canonical, _ => true).Should().BeTrue();
        canonical.Should().Be(candidate);
    }

    [Fact]
    public void ExplorerStartInfo_AlwaysQuotesThePath_AndUsesTheWindowsExplorer()
    {
        // Explorer splits an unquoted argument at a comma: "…\common\Foo,Bar" would open "Foo" (or Documents).
        const string withComma = @"D:\SteamLibrary\steamapps\common\Foo,Bar";
        GameFolderPolicy.TryValidateGameFolder(withComma, out string canonical, _ => true).Should().BeTrue();

        var psi = GameFolderPolicy.ExplorerStartInfo(canonical);

        psi.UseShellExecute.Should().BeFalse();
        psi.FileName.Should().Be(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            "a bare explorer.exe is searched in the app folder and the working directory before System32");
        psi.ArgumentList.Should().BeEmpty();
        psi.Arguments.Should().Be($"\"{withComma}\"");
    }

    [Fact]
    public void TryValidateGameFolder_RejectsCommonRootItself_OutsideCommon_Traversal_MissingFolder_AndExecutableFile()
    {
        string commonDir = Path.Combine(_root, "Steam", "steamapps", "common");
        string validGame = Path.Combine(commonDir, "Portal");
        string outsideGame = Path.Combine(_root, "Games", "Portal");
        string siblingCommonEvil = Path.Combine(_root, "Steam", "steamapps", "commonEvil", "Portal");
        string missingGame = Path.Combine(commonDir, "MissingGame");
        string exeFile = Path.Combine(validGame, "portal.exe");

        Directory.CreateDirectory(validGame);
        Directory.CreateDirectory(outsideGame);
        Directory.CreateDirectory(siblingCommonEvil);
        File.WriteAllBytes(exeFile, [0x4D, 0x5A]);

        GameFolderPolicy.TryValidateGameFolder(commonDir, out _).Should().BeFalse("common folder itself is not a game folder");
        GameFolderPolicy.TryValidateGameFolder(outsideGame, out _).Should().BeFalse("outside steamapps\\common");
        GameFolderPolicy.TryValidateGameFolder(siblingCommonEvil, out _).Should().BeFalse("sibling folder commonEvil must not match");
        GameFolderPolicy.TryValidateGameFolder(missingGame, out _).Should().BeFalse("directory does not exist");
        GameFolderPolicy.TryValidateGameFolder(exeFile, out _).Should().BeFalse("an executable file is not a directory");

        string traversal = Path.Combine(validGame, "..", "..", "..", "Games", "Portal");
        GameFolderPolicy.TryValidateGameFolder(traversal, out _).Should().BeFalse("dot-dot traversal must be rejected");
        GameFolderPolicy.TryValidateGameFolder(validGame + " ", out _, _ => true).Should().BeFalse("trailing space segment must be rejected");
        GameFolderPolicy.TryValidateGameFolder(validGame + ".", out _, _ => true).Should().BeFalse("trailing dot segment must be rejected");
    }
}
