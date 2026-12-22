using System.IO;
using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Pins apply-and-revert for a Denuvo fix: what gets backed up, what gets restored, and — more
/// importantly — what the revert refuses to touch.
///
/// <para>
/// A revert rewrites and deletes files inside the user's game folder, so the interesting cases are all
/// the ones where it must NOT act: a file something else replaced after the fix wrote it, a record entry
/// pointing outside the game folder, and an "added" entry with no hash to verify against.
/// </para>
/// </summary>
public class DenuvoFixRevertTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    private readonly string _game;
    private readonly DenuvoFixService _fixes = new();

    private const long AppId = 730;
    private const string FixId = "online-fix:5e01e852";

    public DenuvoFixRevertTests()
    {
        _game = Path.Combine(_dir, "game");
        Directory.CreateDirectory(_game);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
        GC.SuppressFinalize(this);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Build a fix archive from entry-name → contents.</summary>
    private string Archive(params (string Name, string Body)[] entries)
    {
        string path = Path.Combine(_dir, $"fix-{Guid.NewGuid():N}.zip");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (name, body) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(Encoding.UTF8.GetBytes(body));
        }
        return path;
    }

    private string GamePath(string rel) => Path.Combine(_game, rel.Replace('/', Path.DirectorySeparatorChar));

    private void Existing(string rel, string body)
    {
        string p = GamePath(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, body);
    }

    private FixApplyResult Apply(string zip) => _fixes.Apply(zip, AppId, FixId, _game);
    private FixRevertResult Revert() => _fixes.Revert(FixId, _game);

    // ── Apply ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Applying_extracts_the_archive_and_leaves_a_record_that_makes_it_revertable()
    {
        Existing("steam_api64.dll", "original");

        var result = Apply(Archive(("steam_api64.dll", "patched")));

        result.Ok.Should().BeTrue();
        File.ReadAllText(GamePath("steam_api64.dll")).Should().Be("patched");
        DenuvoFixService.IsApplied(_game, FixId).Should().BeTrue();
    }

    [Fact]
    public void A_fix_id_carrying_path_characters_still_produces_a_usable_record_name()
    {
        // "online-fix:5e01e852" has a colon, illegal in a Windows path segment. The raw id stays in the
        // record; only the filename is sanitised.
        Apply(Archive(("a.txt", "x"))).Ok.Should().BeTrue();

        DenuvoFixService.IsApplied(_game, FixId).Should().BeTrue();
    }

    [Fact]
    public void An_entry_naming_its_way_out_of_the_game_folder_is_refused_not_written()
    {
        var result = Apply(Archive((@"..\..\evil.dll", "pwned")));

        result.Failed.Should().Be(1);
        File.Exists(Path.Combine(_dir, "evil.dll")).Should().BeFalse();
    }

    [Fact]
    public void Backups_are_keyed_by_the_full_relative_path_not_just_the_file_name()
    {
        // Fix archives routinely ship the same name in several folders. Keying by name alone collapsed them
        // onto one .bak, so a revert restored one file with the other's contents — or, once the .bak had
        // been consumed, silently restored nothing.
        Existing("bin/steam_api64.dll", "original-bin");
        Existing("lib/steam_api64.dll", "original-lib");

        Apply(Archive(("bin/steam_api64.dll", "patched-bin"), ("lib/steam_api64.dll", "patched-lib")))
            .Ok.Should().BeTrue();
        Revert().Ok.Should().BeTrue();

        File.ReadAllText(GamePath("bin/steam_api64.dll")).Should().Be("original-bin");
        File.ReadAllText(GamePath("lib/steam_api64.dll")).Should().Be("original-lib");
    }

    // ── Revert ────────────────────────────────────────────────────────────────

    [Fact]
    public void Reverting_restores_a_modified_file_and_deletes_one_the_fix_added()
    {
        Existing("steam_api64.dll", "original");

        Apply(Archive(("steam_api64.dll", "patched"), ("extra.dll", "new")));
        var result = Revert();

        result.Ok.Should().BeTrue();
        result.Restored.Should().Be(1);
        result.Deleted.Should().Be(1);
        File.ReadAllText(GamePath("steam_api64.dll")).Should().Be("original");
        File.Exists(GamePath("extra.dll")).Should().BeFalse();
    }

    [Fact]
    public void A_completed_revert_clears_the_record_and_the_backups_so_the_fix_reads_as_unapplied()
    {
        Existing("a.dll", "original");
        Apply(Archive(("a.dll", "patched")));

        Revert().Ok.Should().BeTrue();

        DenuvoFixService.IsApplied(_game, FixId).Should().BeFalse();
        Directory.EnumerateFileSystemEntries(Path.Combine(_game, ".luatools-fix"))
            .Should().BeEmpty();
    }

    [Fact]
    public void Reverting_something_that_was_never_applied_says_so_instead_of_failing_loudly()
    {
        Revert().Outcome.Should().Be(FixRevertOutcome.NoRecord);
    }

    // ── Refusals: the part that protects the user's files ─────────────────────

    [Fact]
    public void A_file_replaced_after_the_fix_wrote_it_is_reported_as_a_conflict_not_overwritten()
    {
        // The usual cause is a second fix layered on top, whose own backup holds our version. Restoring
        // ours over it would throw that away. A game update or a hand-edit lands here too.
        Existing("steam_api64.dll", "original");
        Apply(Archive(("steam_api64.dll", "patched")));
        File.WriteAllText(GamePath("steam_api64.dll"), "someone else's version");

        var result = Revert();

        result.Outcome.Should().Be(FixRevertOutcome.Conflict);
        result.ConflictFile.Should().Be("steam_api64.dll");
        File.ReadAllText(GamePath("steam_api64.dll")).Should().Be("someone else's version");
        DenuvoFixService.IsApplied(_game, FixId).Should().BeTrue(); // still revertable later
    }

    [Fact]
    public void An_added_file_someone_else_replaced_is_left_alone_rather_than_deleted()
    {
        Apply(Archive(("extra.dll", "new")));
        File.WriteAllText(GamePath("extra.dll"), "theirs now");

        Revert().Outcome.Should().Be(FixRevertOutcome.Conflict);
        File.Exists(GamePath("extra.dll")).Should().BeTrue();
    }

    [Fact]
    public void A_revert_retried_after_an_earlier_one_restored_the_file_is_not_treated_as_a_conflict()
    {
        // HashBefore is the second accepted hash for exactly this: a partial revert that already put the
        // original back must not report the restored file as foreign when the user retries.
        Existing("a.dll", "original");
        Apply(Archive(("a.dll", "patched")));
        File.WriteAllText(GamePath("a.dll"), "original"); // as if a previous attempt had restored it

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("a.dll")).Should().Be("original");
    }

    [Fact]
    public void A_record_entry_pointing_outside_the_game_folder_is_refused_never_deleted()
    {
        // The record lives in a user-writable folder and a fix archive can plant one. This branch DELETES,
        // so the path gets the same containment check the extract does.
        string outside = Path.Combine(_dir, "precious.txt");
        File.WriteAllText(outside, "keep me");

        Apply(Archive(("a.dll", "x")));
        PlantRecord($$"""
        {
          "appId": {{AppId}},
          "fixId": "{{FixId}}",
          "appliedAt": "2026-01-01T00:00:00Z",
          "files": [
            { "relativePath": "../precious.txt", "action": "added", "hashAfter": "deadbeef" }
          ]
        }
        """);

        var result = Revert();

        result.Outcome.Should().Be(FixRevertOutcome.Partial);
        File.Exists(outside).Should().BeTrue();
    }

    [Fact]
    public void An_added_entry_with_no_hash_is_refused_rather_than_deleted_unverified()
    {
        // AMETHYST HARDENING, stricter than upstream. FileHash.Matches answers "true" to a null expected
        // hash ("nothing to check"), which on a DELETE branch means deleting unverified. Every record this
        // app writes carries a hash, so requiring one costs nothing real and closes the planted-record case.
        Existing("keep.dll", "a real game file");

        Apply(Archive(("a.dll", "x")));
        PlantRecord($$"""
        {
          "appId": {{AppId}},
          "fixId": "{{FixId}}",
          "appliedAt": "2026-01-01T00:00:00Z",
          "files": [
            { "relativePath": "keep.dll", "action": "added" }
          ]
        }
        """);

        var result = Revert();

        result.Outcome.Should().Be(FixRevertOutcome.Partial);
        File.Exists(GamePath("keep.dll")).Should().BeTrue();
    }

    [Fact]
    public void A_modified_entry_whose_backup_is_missing_is_an_error_not_a_silent_success()
    {
        // The original is gone for good and the file is still patched. Reporting success here would tell
        // the user their game is clean when it is not.
        Existing("a.dll", "original");
        Apply(Archive(("a.dll", "patched")));

        string backups = Path.Combine(_game, ".luatools-fix", DenuvoFixServiceKey);
        Directory.Delete(backups, recursive: true);

        var result = Revert();

        result.Outcome.Should().Be(FixRevertOutcome.Partial);
        result.Errors.Should().Be(1);
        DenuvoFixService.IsApplied(_game, FixId).Should().BeTrue(); // record kept, so it stays retryable
    }

    [Fact]
    public async Task Two_concurrent_applies_to_the_same_game_folder_are_serialized_without_overlap()
    {
        Existing("shared.dll", "original");
        string zip1 = Archive(("shared.dll", "patched-1"), ("only1.dll", "one"));
        string zip2 = Archive(("shared.dll", "patched-2"), ("only2.dll", "two"));

        using var firstHoldCts = new CancellationTokenSource();
        var gateField = typeof(DenuvoFixService).GetMethod("GateFor", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var gate = (SemaphoreSlim)gateField.Invoke(null, [_game])!;

        // Hold the per-folder gate to prove ApplyAsync waits on it and respects CancellationToken / serialization.
        await gate.WaitAsync();
        bool secondCompletedWhileGateHeld = false;

        var apply1Task = Task.Run(async () =>
        {
            var r = await _fixes.ApplyAsync(zip1, AppId, "fix-concurrent-1", _game);
            secondCompletedWhileGateHeld = gate.CurrentCount > 0;
            return r;
        });

        await Task.Delay(40);
        apply1Task.IsCompleted.Should().BeFalse("ApplyAsync must wait on the per-installDir SemaphoreSlim gate");

        var apply2Task = Task.Run(() => _fixes.ApplyAsync(zip2, AppId, "fix-concurrent-2", _game));
        gate.Release();

        var results = await Task.WhenAll(apply1Task, apply2Task);
        results[0].Ok.Should().BeTrue();
        results[1].Ok.Should().BeTrue();
        secondCompletedWhileGateHeld.Should().BeFalse();
        DenuvoFixService.IsApplied(_game, "fix-concurrent-1").Should().BeTrue();
        DenuvoFixService.IsApplied(_game, "fix-concurrent-2").Should().BeTrue();
        File.Exists(GamePath("only1.dll")).Should().BeTrue();
        File.Exists(GamePath("only2.dll")).Should().BeTrue();
    }

    // ── Failures halfway through a write: the original must survive ────────────

    [Fact]
    public void Apply_and_revert_round_trip_leaves_the_exact_original_and_no_temp_files()
    {
        Existing("bin/a.dll", "original");

        Apply(Archive(("bin/a.dll", "patched"), ("bin/new.dll", "added"))).Ok.Should().BeTrue();
        File.ReadAllText(GamePath("bin/a.dll")).Should().Be("patched");
        File.ReadAllText(GamePath("bin/new.dll")).Should().Be("added");
        TempFiles().Should().BeEmpty();

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("bin/a.dll")).Should().Be("original");
        File.Exists(GamePath("bin/new.dll")).Should().BeFalse();
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void An_extract_that_fails_leaves_the_game_file_whole_through_apply_and_revert()
    {
        // The data loss this pins: the extract truncated game.dll to 0 bytes, the failed entry stayed out of
        // the record, and the revert then said Done and deleted the only copy of the original.
        Existing("game.dll", "original");
        Existing("other.dll", "original-other");
        string zip = Archive(("other.dll", "patched-other"), ("game.dll", "patched"));
        MakeUnextractable(zip, "game.dll");

        var result = Apply(zip);

        result.Outcome.Should().Be(FixApplyOutcome.PartiallyApplied);
        result.Failed.Should().Be(1);
        File.ReadAllText(GamePath("other.dll")).Should().Be("patched-other");
        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
        TempFiles().Should().BeEmpty();

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("other.dll")).Should().Be("original-other");
        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
    }

    [Fact]
    public void An_extract_that_fails_for_a_new_file_leaves_nothing_at_the_destination()
    {
        string zip = Archive(("new.dll", "added"));
        MakeUnextractable(zip, "new.dll");

        Apply(zip).Outcome.Should().Be(FixApplyOutcome.PartiallyApplied);

        File.Exists(GamePath("new.dll")).Should().BeFalse("a partial file would load as a broken DLL");
        TempFiles().Should().BeEmpty();
    }

    [Fact]
    public void A_provisional_record_that_cannot_be_written_leaves_the_previous_record_and_the_game_alone()
    {
        Existing("a.dll", "original");
        Apply(Archive(("a.dll", "patched"))).Ok.Should().BeTrue();

        using (BlockWrites(RecordPath))
            Apply(Archive(("a.dll", "patched-again"))).Outcome.Should().Be(FixApplyOutcome.RecordFailed);

        File.ReadAllText(GamePath("a.dll")).Should().Be("patched");
        TempFiles().Should().BeEmpty();
        Revert().Ok.Should().BeTrue("the first apply's record must still be readable");
        File.ReadAllText(GamePath("a.dll")).Should().Be("original");
    }

    [Fact]
    public async Task A_settled_record_that_cannot_be_written_leaves_the_provisional_one_revertable()
    {
        Existing("a.dll", "original-a");
        Existing("b.dll", "original-b");
        string zip = Archive(("a.dll", "patched-a"), ("b.dll", "patched-b"));
        MakeUnextractable(zip, "b.dll");

        var result = await ApplyWithSettleBlocked(zip, () => File.Exists(RecordPath));
        result.Outcome.Should().Be(FixApplyOutcome.PartiallyApplied);

        File.Exists(BackupPath("a.dll")).Should().BeTrue();
        File.Exists(BackupPath("b.dll")).Should().BeTrue();
        TempFiles().Should().BeEmpty();
        Revert().Ok.Should().BeTrue("the provisional record still names both files");
        File.ReadAllText(GamePath("a.dll")).Should().Be("original-a");
        File.ReadAllText(GamePath("b.dll")).Should().Be("original-b");
    }

    [Fact]
    public void A_restore_that_fails_halfway_keeps_the_file_whole_and_the_revert_retryable()
    {
        // Copied in place, the failure deleted the game file: Windows drops the destination of a failed copy.
        string original = new('o', 4 * 1024 * 1024);
        Existing("a.dll", original);
        Apply(Archive(("a.dll", "patched"))).Ok.Should().BeTrue();

        using (var bak = new FileStream(BackupPath("a.dll"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            bak.Lock(original.Length - 1024, 1024); // the copy reads most of the backup, then fails
            Revert().Outcome.Should().Be(FixRevertOutcome.Partial);
        }

        File.ReadAllText(GamePath("a.dll")).Should().Be("patched");
        File.Exists(BackupPath("a.dll")).Should().BeTrue();
        DenuvoFixService.IsApplied(_game, FixId).Should().BeTrue();
        TempFiles().Should().BeEmpty();

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("a.dll")).Should().Be(original);
    }

    // ── Applying again on top of itself ────────────────────────────────────────

    [Fact]
    public void A_reapply_over_a_file_it_cannot_replace_keeps_the_entry_and_the_revert_restores_the_original()
    {
        // The data loss this pins: the failed entry dropped out of the record, and the revert then said Done,
        // deleted the .bak and left the fix in place.
        Existing("game.dll", "original");
        Apply(Archive(("game.dll", "patched"))).Ok.Should().BeTrue();

        using (new FileStream(GamePath("game.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Apply(Archive(("game.dll", "patched-again"))).Outcome.Should().Be(FixApplyOutcome.PartiallyApplied);

        File.ReadAllText(BackupPath("game.dll")).Should().Be("original");
        var result = Revert();

        result.Ok.Should().BeTrue();
        result.Restored.Should().Be(1);
        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
    }

    [Fact]
    public void A_successful_reapply_still_reverts_to_the_first_original()
    {
        Existing("game.dll", "original");
        Apply(Archive(("game.dll", "patched-1"))).Ok.Should().BeTrue();
        Apply(Archive(("game.dll", "patched-2"))).Ok.Should().BeTrue();

        Revert().Ok.Should().BeTrue();

        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
    }

    [Fact]
    public void After_a_reapply_a_retried_revert_still_recognises_the_restored_original()
    {
        // HashBefore used to be taken from the game file, which on a re-apply already holds the fix.
        Existing("game.dll", "original");
        Apply(Archive(("game.dll", "patched-1"))).Ok.Should().BeTrue();
        Apply(Archive(("game.dll", "patched-2"))).Ok.Should().BeTrue();
        File.WriteAllText(GamePath("game.dll"), "original"); // as if a previous attempt had restored it

        Revert().Outcome.Should().Be(FixRevertOutcome.Done);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_the_fix_added_is_still_deleted_after_a_reapply(bool secondApplyFails)
    {
        // It exists on the second apply, so it was taken for a game file: the revert "restored" the fix.
        Apply(Archive(("new.dll", "added"))).Ok.Should().BeTrue();

        using (secondApplyFails
            ? new FileStream(GamePath("new.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)
            : null)
            Apply(Archive(("new.dll", "added-again"))).Ok.Should().Be(!secondApplyFails);

        Revert().Ok.Should().BeTrue();
        File.Exists(GamePath("new.dll")).Should().BeFalse();
    }

    [Fact]
    public void An_entry_the_new_archive_no_longer_ships_stays_revertable()
    {
        Existing("a.dll", "original-a");
        Existing("b.dll", "original-b");
        Apply(Archive(("a.dll", "patched-a"), ("b.dll", "patched-b"), ("extra.dll", "added"))).Ok.Should().BeTrue();
        Apply(Archive(("a.dll", "patched-a2"))).Ok.Should().BeTrue();

        Revert().Ok.Should().BeTrue();

        File.ReadAllText(GamePath("a.dll")).Should().Be("original-a");
        File.ReadAllText(GamePath("b.dll")).Should().Be("original-b");
        File.Exists(GamePath("extra.dll")).Should().BeFalse();
    }

    [Fact]
    public async Task A_reapply_that_cannot_settle_still_lists_the_earlier_entries()
    {
        // Here the provisional record is what survives, so it has to carry the earlier entries too.
        Existing("a.dll", "original-a");
        Existing("b.dll", "original-b");
        Apply(Archive(("a.dll", "patched-a"), ("b.dll", "patched-b"))).Ok.Should().BeTrue();
        string zip = Archive(("a.dll", "patched-a-again"), ("broken.dll", "x"));
        MakeUnextractable(zip, "broken.dll");

        // Length is read from the directory entry, so polling it cannot block the rename that publishes it.
        await ApplyWithSettleBlocked(zip, () => new FileInfo(GamePath("a.dll")).Length == "patched-a-again".Length);

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("a.dll")).Should().Be("original-a");
        File.ReadAllText(GamePath("b.dll")).Should().Be("original-b");
    }

    [Fact]
    public void An_original_is_still_restored_when_its_file_vanished_before_the_reapply()
    {
        // An antivirus quarantining the patched DLL is the usual way there. Recorded as "added", the revert
        // would delete the new copy and then the .bak.
        Existing("game.dll", "original");
        Apply(Archive(("game.dll", "patched"))).Ok.Should().BeTrue();
        File.Delete(GamePath("game.dll"));
        Apply(Archive(("game.dll", "patched"))).Ok.Should().BeTrue();

        Revert().Ok.Should().BeTrue();

        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
    }

    [Fact]
    public void Someone_elses_file_where_the_fix_had_added_one_is_backed_up_not_treated_as_ours()
    {
        Apply(Archive(("new.dll", "added"))).Ok.Should().BeTrue();
        File.WriteAllText(GamePath("new.dll"), "theirs"); // a game update started shipping it
        Apply(Archive(("new.dll", "added"))).Ok.Should().BeTrue();

        Revert().Ok.Should().BeTrue();

        File.ReadAllText(GamePath("new.dll")).Should().Be("theirs");
    }

    [Fact]
    public void A_backup_the_user_lost_does_not_block_a_reapply_once_the_game_file_is_original_again()
    {
        Existing("game.dll", "original");
        Apply(Archive(("game.dll", "patched"))).Ok.Should().BeTrue();
        File.Delete(BackupPath("game.dll"));
        File.WriteAllText(GamePath("game.dll"), "original"); // Steam's "verify integrity of game files"

        Apply(Archive(("game.dll", "patched"))).Ok.Should().BeTrue();

        Revert().Ok.Should().BeTrue();
        File.ReadAllText(GamePath("game.dll")).Should().Be("original");
    }

    // ── Record plumbing ───────────────────────────────────────────────────────

    /// <summary>The sanitised folder/file key the service derives from <see cref="FixId"/>.</summary>
    private static string DenuvoFixServiceKey =>
        string.Concat(FixId.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    /// <summary>Overwrite the record with a hand-built one, to drive cases apply cannot produce.</summary>
    private void PlantRecord(string json) =>
        File.WriteAllText(
            Path.Combine(_game, ".luatools-fix", $"{DenuvoFixServiceKey}.json"), json);

    private string RecordPath => Path.Combine(_game, ".luatools-fix", $"{DenuvoFixServiceKey}.json");

    private string BackupPath(string rel) => Path.Combine(_game, ".luatools-fix", DenuvoFixServiceKey, rel + ".bak");

    private string[] TempFiles() => Directory.GetFiles(_game, "*.tmp", SearchOption.AllDirectories);

    /// <summary>Lets others open and truncate the file but fails every byte they write, like a disk that
    /// fills up. Not sharing delete also refuses a rename over it.</summary>
    private static FileStream BlockWrites(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Lock(0, 1024 * 1024);
        return fs;
    }

    /// <summary>Give one entry a compression method .NET cannot read, so its extract throws after the
    /// destination has been created.</summary>
    private static void MakeUnextractable(string zip, string entryName)
    {
        byte[] bytes = File.ReadAllBytes(zip);
        byte[] name = Encoding.UTF8.GetBytes(entryName);
        int patched = 0;
        // (signature, offset of the method field, offset of the name) for the local and central headers.
        foreach (var (sig, method, nameAt) in new[] { ("PK\u0003\u0004", 8, 30), ("PK\u0001\u0002", 10, 46) })
        {
            byte[] header = Encoding.ASCII.GetBytes(sig);
            for (int i = 0; i + nameAt + name.Length <= bytes.Length; i++)
            {
                if (!bytes.AsSpan(i, 4).SequenceEqual(header)) continue;
                if (!bytes.AsSpan(i + nameAt, name.Length).SequenceEqual(name)) continue;
                bytes[i + method] = 99;
                patched++;
            }
        }
        patched.Should().Be(2, "both headers must name the entry");
        File.WriteAllBytes(zip, bytes);
    }

    /// <summary>Apply an archive with one unextractable entry, and make the final record write fail. That
    /// entry logs between the two record writes, so holding the log's lock parks the apply exactly there,
    /// once <paramref name="reachedEntries"/> says the provisional record is on disk.</summary>
    private async Task<FixApplyResult> ApplyWithSettleBlocked(string zip, Func<bool> reachedEntries)
    {
        object logLock = typeof(AppLog)
            .GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .GetValue(null)!;
        Task<FixApplyResult> apply;
        FileStream blocked;
        lock (logLock)
        {
            apply = Task.Run(() => Apply(zip));
            SpinWait.SpinUntil(reachedEntries, TimeSpan.FromSeconds(10)).Should().BeTrue();
            blocked = BlockWrites(RecordPath);
        }
        using (blocked) return await apply;
    }
}
