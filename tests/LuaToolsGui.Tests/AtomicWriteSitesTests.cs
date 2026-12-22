using System.IO;
using System.Reflection;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The places that rewrite a file the user cannot recreate (a game exe, the live lua, two third-party
/// configs): a write that fails must leave what was there. Temp directories only; no Steam, no Steamless.
/// </summary>
public sealed class AtomicWriteSitesTests : IDisposable
{
    private const long AppId = 386940;

    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AtomicWriteSitesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private string P(string name) => Path.Combine(_dir, name);

    private string[] TempFiles() => Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories);

    /// <summary>Others may read and write the file but not rename over it.</summary>
    private static FileStream HoldWithoutDeleteSharing(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    // ── Steamless ──────────────────────────────────────────────────────────────

    private string Exe(string body)
    {
        string exe = P($"game{Guid.NewGuid():N}.exe");
        File.WriteAllText(exe, body);
        return exe;
    }

    private static Task<SteamlessResult> Patch(string exe, Action<string> cli) =>
        SteamlessService.PatchExesAsync([exe], (path, _) => { cli(path); return Task.CompletedTask; }, CancellationToken.None);

    [Fact]
    public async Task Steamless_swaps_the_unpacked_exe_in_and_keeps_the_first_original_as_bak()
    {
        string exe = Exe("original");

        (await Patch(exe, e => File.WriteAllText(e + ".unpacked.exe", "patched"))).Patched.Should().Be(1);
        (await Patch(exe, e => File.WriteAllText(e + ".unpacked.exe", "patched-again"))).Patched.Should().Be(1);

        File.ReadAllText(exe).Should().Be("patched-again");
        File.ReadAllText(exe + ".bak").Should().Be("original");
        File.Exists(exe + ".unpacked.exe").Should().BeFalse();
    }

    [Fact]
    public async Task Steamless_keeps_the_game_exe_when_the_new_one_is_held_and_logs_it()
    {
        // An antivirus scanning the fresh exe: it cannot be moved. Delete-then-move lost the game's exe here.
        string exe = Exe("original");
        FileStream? scanner = null;
        SteamlessResult result;
        try
        {
            result = await Patch(exe, e =>
            {
                File.WriteAllText(e + ".unpacked.exe", "patched");
                scanner = new FileStream(e + ".unpacked.exe", FileMode.Open, FileAccess.Read, FileShare.Read);
            });
        }
        finally { scanner?.Dispose(); }

        result.Should().BeEquivalentTo(new { Patched = 0, Unchanged = 1 });
        File.ReadAllText(exe).Should().Be("original");
        TestLogRedirect.ReadLog().Should().Contain(Path.GetFileName(exe));
    }

    [Fact]
    public async Task Steamless_logs_a_failed_run_and_counts_it_as_unchanged()
    {
        string exe = Exe("original");
        string why = "boom-" + Guid.NewGuid().ToString("N");

        (await Patch(exe, _ => throw new InvalidOperationException(why))).Unchanged.Should().Be(1);

        File.ReadAllText(exe).Should().Be("original");
        TestLogRedirect.ReadLog().Should().Contain(why);
    }

    // ── LuaVault: the lua Steam loads ──────────────────────────────────────────

    private LuaVault Vault(out string live)
    {
        string plugIn = P("stplug-in");
        Directory.CreateDirectory(plugIn);
        live = Path.Combine(plugIn, $"{AppId}.lua");
        return new LuaVault(() => plugIn, P("luavault"));
    }

    [Fact]
    public void Saving_the_live_lua_writes_exactly_the_text()
    {
        var vault = Vault(out string live);
        File.WriteAllText(live, "addappid(1)\n");

        vault.WriteLive(AppId, "addappid(2)\n").Should().BeTrue();

        File.ReadAllText(live).Should().Be("addappid(2)\n");
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void A_save_that_cannot_be_written_leaves_the_live_lua_whole_and_logs_it()
    {
        var vault = Vault(out string live);
        File.WriteAllText(live, "addappid(1)\n");

        using (var disk = HoldWithoutDeleteSharing(live))
        {
            disk.Lock(0, 1024 * 1024); // writing in place truncates first, then fails here
            vault.WriteLive(AppId, "addappid(2)\n").Should().BeFalse();
        }

        File.ReadAllText(live).Should().Be("addappid(1)\n");
        TempFiles().Should().BeEmpty();
        TestLogRedirect.ReadLog().Should().Contain($"could not write the live lua for {AppId}");
    }

    [Fact]
    public void Applying_a_preset_copies_it_verbatim()
    {
        var vault = Vault(out string live);
        File.WriteAllText(live, "addappid(1)\n");
        var preset = vault.SaveText(AppId, "addappid(2)\n", "preset")!;

        vault.Apply(AppId, preset).Should().BeTrue();

        File.ReadAllText(live).Should().Be("addappid(2)\n");
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void A_preset_that_fails_halfway_through_the_copy_leaves_the_live_lua_in_place()
    {
        // Copied straight onto the live file, Windows drops the destination of a failed copy.
        var vault = Vault(out string live);
        File.WriteAllText(live, "addappid(1)\n");
        string big = "addappid(2)\n" + string.Concat(Enumerable.Repeat("-- padding padding padding\n", 100_000));
        var preset = vault.SaveText(AppId, big, "preset")!;
        string stored = Path.Combine(P("luavault"), AppId.ToString(), preset.Hash + ".lua");

        using (var bad = new FileStream(stored, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            bad.Lock(bad.Length - 1024, 1024); // the copy reads most of it, then fails
            vault.Apply(AppId, preset).Should().BeFalse();
        }

        File.ReadAllText(live).Should().Be("addappid(1)\n");
        TempFiles().Should().BeEmpty();
    }

    // ── opensteamtool.toml ─────────────────────────────────────────────────────

    private string Toml => P("opensteamtool.toml");

    private void EnsureLuaPath() => UnlockerService.EnsureOpenSteamToolLuaPath(_dir);

    [Theory]
    [InlineData("[lua]\npaths = [\"a\"]\n")]
    [InlineData("[lua]\npaths = []\n")]
    [InlineData("[lua]\npaths = [\n  \"a\",\n  # old = \"b\"\n  \"C:/x=y\"\n]\n[other]\nk = [1]\n")]
    [InlineData("[lua]\nother = 1\n")]
    [InlineData("[core]\nk = 1\n")]
    public void A_well_formed_config_gains_our_path(string before)
    {
        File.WriteAllText(Toml, before);

        EnsureLuaPath();

        File.ReadAllText(Toml).Should().Contain("\"config/stplug-in\"");
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void A_missing_config_is_created()
    {
        EnsureLuaPath();

        File.ReadAllText(Toml).Should().Be("[lua]\npaths = [\"config/stplug-in\"]\n");
    }

    [Theory]
    [InlineData("[lua]\npaths = [\"a\",\n")]                      // no ']' anywhere
    [InlineData("[lua]\npaths = [\"a\",\nfiles = [\"b\"]\n")]    // the only ']' belongs to another key
    [InlineData("[lua]\npaths = [\n[other]\nk = [1]\n")]         // the section ends first
    public void An_unclosed_paths_array_is_left_exactly_as_it_was(string before)
    {
        File.WriteAllText(Toml, before);

        EnsureLuaPath(); // used to throw ArgumentOutOfRangeException, or edit the next key's array

        File.ReadAllText(Toml).Should().Be(before);
    }

    [Theory]
    [InlineData("[core]\nk = 1\n")]           // appends the section
    [InlineData("[lua]\nother = 1\n")]        // inserts the key
    [InlineData("[lua]\npaths = [\"a\"]\n")]  // extends the array
    public void A_config_that_cannot_be_replaced_is_not_rewritten_in_place(string before)
    {
        File.WriteAllText(Toml, before);

        using (HoldWithoutDeleteSharing(Toml))
        {
            Action act = EnsureLuaPath;
            act.Should().Throw<Exception>().Where(e => e is IOException || e is UnauthorizedAccessException);
        }

        File.ReadAllText(Toml).Should().Be(before);
        TempFiles().Should().BeEmpty();
    }

    // ── Millennium config.json ─────────────────────────────────────────────────

    private const string MillenniumConfig = """{"plugins":{"enabledPlugins":["luatools","other"]},"keep":1}""";

    private void DisableMillenniumPlugin()
    {
        var settings = new SettingsService(P("settings")) { SteamPathOverride = _dir };
        var steam = new SteamService(settings);
        steam.EffectivePath.Should().Be(_dir, "this must never reach the real Steam folder");

        var installer = new PluginInstallerService(steam, null!, null!, null!, null!, null!, null!, null!, null!);
        string? env = Environment.GetEnvironmentVariable("MILLENNIUM__CONFIG_PATH");
        Environment.SetEnvironmentVariable("MILLENNIUM__CONFIG_PATH", null); // nor a real Millennium config
        try
        {
            typeof(PluginInstallerService)
                .GetMethod("SetMillenniumLuatoolsEnabled", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(installer, [false, null]);
        }
        finally { Environment.SetEnvironmentVariable("MILLENNIUM__CONFIG_PATH", env); }
    }

    private string MillenniumPath()
    {
        string path = Path.Combine(_dir, "millennium", "config", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, MillenniumConfig);
        return path;
    }

    [Fact]
    public void Disabling_the_plugin_edits_only_our_entry_in_the_millennium_config()
    {
        string path = MillenniumPath();

        DisableMillenniumPlugin();

        File.ReadAllText(path).Should().NotContain("luatools").And.Contain("other").And.Contain("keep");
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void A_millennium_config_that_cannot_be_replaced_is_not_rewritten_in_place()
    {
        string path = MillenniumPath();

        using (HoldWithoutDeleteSharing(path))
            DisableMillenniumPlugin(); // best effort: logged, never thrown

        File.ReadAllText(path).Should().Be(MillenniumConfig);
        TempFiles().Should().BeEmpty();
    }
}
