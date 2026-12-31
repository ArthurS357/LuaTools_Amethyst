using System.Globalization;
using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The pure rule behind Settings → Maintenance: which folder names are backups this app made, and which
/// paths a recursive delete may touch. Everything here is string-only; the disk side is
/// <see cref="BackupServiceTests"/>.
/// </summary>
public class BackupInventoryTests
{
    private const string Root = @"D:\Steam";

    // ── Classification ───────────────────────────────────────────────

    [Theory]
    [InlineData("AmethystTool-backup-20261020-141123", BackupKind.AmethystTool)]
    [InlineData("Removal-backup-20261020-141123", BackupKind.Removal)]
    public void A_backup_folder_name_is_recognised(string name, BackupKind kind) =>
        BackupInventory.ClassifyFolder(name).Should().Be(kind);

    [Theory]
    [InlineData("AmethystTool-backup-invalid")]          // prefix right, no timestamp
    [InlineData("AmethystTool-backup-20261320-141123")]  // month 13
    [InlineData("AmethystTool-backup-20261020-141123x")] // trailing junk
    [InlineData("AmethystTool-backup-20261020")]         // date only
    [InlineData("amethysttool-backup-20261020-141123")]  // case: the app never writes it this way
    [InlineData("Removal-backup-")]
    [InlineData("dwmapi.dll")]
    [InlineData("config")]
    [InlineData("depotcache")]
    [InlineData("steamapps")]
    [InlineData("Something-backup-20261020-141123")]     // generic "*-backup-*" is NOT ours
    public void Anything_else_is_not_a_backup(string name) =>
        BackupInventory.ClassifyFolder(name).Should().BeNull();

    [Fact]
    public void The_creation_time_comes_from_the_name_in_local_time()
    {
        BackupInventory.TryParse("Removal-backup-20261020-141123", out _, out var createdUtc).Should().BeTrue();

        createdUtc.Should().Be(new DateTime(2026, 10, 20, 14, 11, 23, DateTimeKind.Local).ToUniversalTime());
    }

    [Fact]
    public void The_written_folder_stamps_are_gregorian_under_a_ui_language_with_another_calendar()
    {
        var now = new DateTime(2026, 10, 20, 14, 11, 23, DateTimeKind.Local);
        string?[] written;

        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("th-TH"); // Buddhist calendar: 2569
        try
        {
            var files = new HashSet<string>(AmethystToolPlan.PayloadFiles, StringComparer.OrdinalIgnoreCase);
            written =
            [
                AmethystToolPlan.Create(Root, @"D:\staged", files, files, now).BackupDirectory,
                // A removal backup is <root>\<stamped folder>\<plugin id>.
                Path.GetDirectoryName(
                    PluginRemoval.Create(Root, "amethysttool", ["dwmapi.dll"], files, new HashSet<string>(), now)
                        .BackupDirectory),
            ];
        }
        finally { CultureInfo.CurrentCulture = culture; }

        written.Select(Path.GetFileName).Should().Equal(
            "AmethystTool-backup-20261020-141123", "Removal-backup-20261020-141123");
    }

    /// <summary>Folders written before the fix under the Thai UI keep their year 2569 on disk.</summary>
    [Fact]
    public void A_folder_already_stamped_with_a_Buddhist_year_is_listed_but_never_counts_as_old()
    {
        BackupInventory.TryParse("Removal-backup-25691020-141123", out var kind, out var createdUtc).Should().BeTrue();
        var entry = new BackupEntry("x", @"D:\Steam\x", createdUtc, 0, 0, kind);

        BackupInventory.OlderThan([entry], new DateTime(2036, 1, 1, 0, 0, 0, DateTimeKind.Utc), 30)
            .Should().BeEmpty();
    }

    // ── Containment ──────────────────────────────────────────────────

    [Theory]
    [InlineData(@"D:\Steam\AmethystTool-backup-x", @"D:\Steam", true)]
    [InlineData(@"D:\Steam\AmethystTool-backup-x", @"D:\Steam\", true)]     // root given with its separator
    [InlineData(@"d:\steam\Removal-backup-x", @"D:\Steam", true)]           // Windows paths are case-insensitive
    [InlineData(@"D:\Steam2\AmethystTool-backup-x", @"D:\Steam", false)]    // prefix "Steam2" must not pass
    [InlineData(@"D:\Windows", @"D:\Steam", false)]
    [InlineData(@"D:\Steam\..\Windows", @"D:\Steam", false)]                // normalised before comparing
    [InlineData(@"D:\Steam", @"D:\Steam", false)]                           // the root itself is not inside it
    [InlineData(@"\\server\share\Steam\x", @"D:\Steam", false)]
    public void Only_paths_strictly_inside_the_Steam_root_pass(string path, string root, bool inside) =>
        BackupInventory.IsInsideSteamRoot(path, root).Should().Be(inside);

    // ── The delete gate ──────────────────────────────────────────────

    private static BackupEntry Entry(string fullPath) =>
        new(Path.GetFileName(fullPath), fullPath, DateTime.UtcNow, 0, 0, BackupKind.AmethystTool);

    [Fact]
    public void A_backup_folder_directly_under_the_root_may_be_deleted() =>
        BackupInventory.MayDelete(Entry(@"D:\Steam\AmethystTool-backup-20261020-141123"), Root).Should().BeTrue();

    [Theory]
    [InlineData(@"D:\Steam2\AmethystTool-backup-20261020-141123")]                 // sibling with a lookalike name
    [InlineData(@"D:\Steam\steamapps\common\Game\AmethystTool-backup-20261020-141123")] // inside, but not a child
    [InlineData(@"D:\Steam\config")]                                              // child, but not a backup
    [InlineData(@"D:\Steam\Removal-backup-20261020-141123\..\config")]            // resolves to a non-backup
    public void Anything_else_is_refused(string fullPath) =>
        BackupInventory.MayDelete(Entry(fullPath), Root).Should().BeFalse();

    // ── Loose .bak files in the root ─────────────────────────────────

    [Theory]
    [InlineData("AmethystTool-v1.2.0.dll.bak")]
    [InlineData("AmethystTool-v1.2.0-20260913-230011.dll.bak")]
    [InlineData("AmethystTool-v1.3.0.dll.bak")]
    public void An_AmethystTool_updater_leftover_is_recognised(string name) =>
        BackupInventory.ClassifyFile(name).Should().Be(BackupKind.AmethystToolFile);

    [Theory]
    [InlineData("winmm.dll.bak")]
    [InlineData("steam.exe.BAK")]                        // case-insensitive extension
    [InlineData("AmethystTool-v1.0.0-test.dll.bak")]     // looks like ours, suffix is not a stamp
    [InlineData("AmethystTool.dll.bak")]                 // no version
    public void Any_other_bak_is_listed_as_unknown(string name) =>
        BackupInventory.ClassifyFile(name).Should().Be(BackupKind.UnknownFile);

    [Theory]
    [InlineData("AmethystTool.dll")]
    [InlineData("AmethystTool-v1.2.0.dll")]              // the live DLL, not its backup
    [InlineData("crashhandler64.dll.old")]               // Steam's own leftover, not a .bak
    [InlineData("AmethystTool-v1.2.0.dll.bak.txt")]
    [InlineData(".bak")]
    public void A_file_that_is_not_a_bak_is_ignored(string name) =>
        BackupInventory.ClassifyFile(name).Should().BeNull();

    private static BackupEntry FileEntry(string fullPath, BackupKind kind) =>
        new(Path.GetFileName(fullPath), fullPath, DateTime.UtcNow, 1, null, kind);

    [Fact]
    public void A_bak_file_directly_under_the_root_may_be_deleted() =>
        BackupInventory.MayDelete(FileEntry(@"D:\Steam\AmethystTool-v1.3.0.dll.bak", BackupKind.AmethystToolFile), Root)
            .Should().BeTrue();

    [Theory]
    [InlineData(@"D:\Steam\winmm.dll.bak", BackupKind.AmethystToolFile)]                      // claims a kind its name isn't
    [InlineData(@"D:\Steam\AmethystTool-backup-20261020-141123", BackupKind.AmethystToolFile)] // a folder name posing as a file
    [InlineData(@"D:\Steam\steamapps\common\Game\game.exe.bak", BackupKind.UnknownFile)]      // Denuvo revert copy: not a child
    [InlineData(@"D:\Steam2\AmethystTool-v1.3.0.dll.bak", BackupKind.AmethystToolFile)]       // lookalike sibling root
    [InlineData(@"D:\Steam\steam.exe", BackupKind.UnknownFile)]                               // not a .bak at all
    public void A_file_entry_that_is_not_what_it_claims_is_refused(string fullPath, BackupKind kind) =>
        BackupInventory.MayDelete(FileEntry(fullPath, kind), Root).Should().BeFalse();

    [Fact]
    public void A_folder_entry_claiming_a_file_name_is_refused() =>
        BackupInventory.MayDelete(
            new BackupEntry("AmethystTool-v1.3.0.dll.bak", @"D:\Steam\AmethystTool-v1.3.0.dll.bak", DateTime.UtcNow, 1, 1,
                BackupKind.AmethystTool), Root).Should().BeFalse();

    // ── Age filter ───────────────────────────────────────────────────

    [Fact]
    public void An_unknown_bak_is_never_picked_up_by_the_age_filter()
    {
        var now = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        var entries = new[]
        {
            new BackupEntry("winmm.dll.bak", @"D:\Steam\winmm.dll.bak", now.AddDays(-90), 1, null, BackupKind.UnknownFile),
            new BackupEntry("AmethystTool-v1.2.0.dll.bak", @"D:\Steam\AmethystTool-v1.2.0.dll.bak", now.AddDays(-90), 1, null,
                BackupKind.AmethystToolFile),
        };

        BackupInventory.OlderThan(entries, now, 30).Select(e => e.Name).Should().Equal("AmethystTool-v1.2.0.dll.bak");
    }

    [Fact]
    public void Older_than_means_strictly_older_than_the_cutoff()
    {
        var now = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        BackupEntry At(DateTime t, string n) => new(n, $@"D:\Steam\{n}", t, 0, 0, BackupKind.Removal);
        var entries = new[]
        {
            At(now.AddDays(-30).AddSeconds(-1), "old"),
            At(now.AddDays(-30), "exactly-30-days"),
            At(now.AddDays(-5), "recent"),
        };

        BackupInventory.OlderThan(entries, now, 30).Select(e => e.Name).Should().Equal("old");
    }
}
