using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>1.11.0 Feature 2: batch save backup, last-backup indicator and the optional snapshot before changes.</summary>
public sealed class SaveBatchAndSnapshotTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-savebatch", Guid.NewGuid().ToString("N"));
    private readonly string _steam;
    private readonly string _backups;
    private readonly SaveBackupService _svc;

    public SaveBatchAndSnapshotTests()
    {
        _steam = Path.Combine(_dir, "steam");
        _backups = Path.Combine(_dir, "backups");
        Directory.CreateDirectory(Path.Combine(_steam, "userdata"));
        _svc = new SaveBackupService(() => _steam, _backups);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Save(long app, string rel, string content)
    {
        string path = Path.Combine(_steam, "userdata", "111", app.ToString(), rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public async Task Batch_backs_up_each_game_skips_one_in_use_and_counts_the_rest()
    {
        Save(901, "remote/save.dat", "a");
        string held = Save(902, "remote/save.dat", "b");
        var reports = new List<(int, int)>();

        SaveBatchSummary summary;
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            summary = await _svc.BackupManyAsync([(901, "Alpha"), (902, "Beta"), (903, "Gamma")],
                new SyncProgress(reports), CancellationToken.None);
        }

        summary.Should().Be(new SaveBatchSummary(Saved: 1, NoSaves: 1, InUse: 1, Failed: 0, Cancelled: false));
        summary.Total.Should().Be(3);
        reports.Should().Equal((1, 3), (2, 3), (3, 3));
        _svc.ListBackups(901).Should().ContainSingle();
        _svc.ListBackups(902).Should().BeEmpty("a save held open is never zipped half-written");
        _svc.LastBackupUtc(901).Should().NotBeNull();
        _svc.LastBackupUtc(903).Should().BeNull();
    }

    [Fact]
    public async Task Batch_counts_an_io_failure_on_one_game_and_keeps_going()
    {
        // Final audit 1.11.0: an IOException from one game used to abort the whole batch with no summary.
        Save(905, "remote/save.dat", "a");
        Save(906, "remote/save.dat", "b");
        int calls = 0;
        var svc = new SaveBackupService(
            () => Interlocked.Increment(ref calls) == 1 ? throw new IOException("save folder vanished") : _steam, _backups);

        var summary = await svc.BackupManyAsync([(905, "Alpha"), (906, "Beta")], null, CancellationToken.None);

        summary.Should().Be(new SaveBatchSummary(Saved: 1, NoSaves: 0, InUse: 0, Failed: 1, Cancelled: false));
        svc.ListBackups(905).Should().BeEmpty();
        svc.ListBackups(906).Should().ContainSingle();
    }

    [Fact]
    public async Task Batch_cancelled_before_start_backs_up_nothing_and_says_so()
    {
        Save(904, "remote/save.dat", "a");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var summary = await _svc.BackupManyAsync([(904, "Alpha")], null, cts.Token);

        summary.Cancelled.Should().BeTrue();
        summary.Saved.Should().Be(0);
        _svc.ListBackups(904).Should().BeEmpty();
        BackupToolsViewModel.Describe(summary).Should().Be(string.Format(Strings.SaveBatch_Cancelled, 0, 0, 0, 0));
    }

    [Fact]
    public void Last_save_backup_text_names_the_date_or_says_none()
    {
        ManageViewModel.DescribeLastSaveBackup(null).Should().Be(Strings.Manage_LastSaveBackup_None);
        ManageViewModel.DescribeLastSaveBackup(new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc))
            .Should().StartWith(Strings.Manage_LastSaveBackup.Split('{')[0]);
    }

    [Fact]
    public async Task Tools_view_model_runs_the_batch_over_stplug_in_and_reports_once()
    {
        using var box = new Ui111.Sandbox(Path.Combine(_dir, "box"), vaultOn: false);
        File.WriteAllText(Path.Combine(box.PlugDir, "905.lua"), "addappid(905)\n");
        var saves = new SaveBackupService(() => box.SteamRoot, Path.Combine(_dir, "box-saves"));
        string save = Path.Combine(box.SteamRoot, "userdata", "111", "905", "remote", "s.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "x");
        var vm = new BackupToolsViewModel(saves, box.Installer, box.AppList, box.Settings, box.Toast);

        vm.BackupAllSavesCommand.CanExecute(null).Should().BeTrue();
        await vm.BackupAllSavesCommand.ExecuteAsync(null);

        vm.IsRunning.Should().BeFalse();
        vm.Status.Should().Be(string.Format(Strings.SaveBatch_Done, 1, 0, 0, 0));
        vm.StatusFailed.Should().BeFalse();
        saves.ListBackups(905).Should().ContainSingle();
        new BackupToolsViewModel().BackupAllSavesCommand.CanExecute(null).Should().BeFalse("no service, no batch");
    }

    [Fact]
    public async Task Snapshot_setting_is_off_by_default_persists_and_a_snapshot_copies_saves_and_the_live_lua_once()
    {
        using var box = new Ui111.Sandbox(Path.Combine(_dir, "snap"), vaultOn: false);
        box.Settings.SnapshotBeforeChanges.Should().BeFalse("default off: nothing changes for existing users");
        var saves = new SaveBackupService(() => box.SteamRoot, Path.Combine(_dir, "snap-saves"));
        var snapshot = new ChangeSnapshot(saves, box.Vault, box.Settings);
        File.WriteAllText(Path.Combine(box.PlugDir, "906.lua"), "addappid(906)\n");
        string save = Path.Combine(box.SteamRoot, "userdata", "111", "906", "remote", "s.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "x");

        (await snapshot.TakeAsync(906, "Snap Game", "test")).Should().BeTrue();
        saves.ListBackups(906).Should().BeEmpty("off: no snapshot");
        box.Vault.GetVariants(906).Should().BeEmpty();

        var vm = new BackupToolsViewModel(settings: box.Settings) { SnapshotBeforeChanges = true };
        new SettingsService(Path.Combine(_dir, "snap", "settings")).SnapshotBeforeChanges.Should().BeTrue("saved in settings.json");
        vm.SnapshotBeforeChanges.Should().BeTrue();

        (await snapshot.TakeAsync(906, "Snap Game", "test")).Should().BeTrue();
        saves.ListBackups(906).Should().ContainSingle();
        var variant = box.Vault.GetVariants(906).Should().ContainSingle().Subject;
        variant.Label.Should().StartWith(Strings.Snapshot_Label.Split('{')[0]);

        box.Vault.Rename(906, variant.Hash, "Mine");
        (await snapshot.TakeAsync(906, "Snap Game", "test")).Should().BeTrue();
        box.Vault.GetVariants(906).Should().ContainSingle().Which.Label.Should().Be("Mine",
            "identical bytes are already in the vault: nothing is captured or renamed");
    }

    [Fact]
    public async Task Snapshot_of_a_game_without_lua_or_saves_succeeds_and_changes_nothing()
    {
        using var box = new Ui111.Sandbox(Path.Combine(_dir, "empty"), vaultOn: false);
        box.Settings.SnapshotBeforeChanges = true;
        var snapshot = new ChangeSnapshot(new SaveBackupService(() => box.SteamRoot, Path.Combine(_dir, "empty-saves")),
            box.Vault, box.Settings);

        (await snapshot.TakeAsync(907, "Nothing", "test")).Should().BeTrue();
        (await snapshot.TakeAsync(0, "Bad", "test")).Should().BeTrue("no appid: nothing to snapshot");
        box.Vault.GetVariants(907).Should().BeEmpty();
    }

    private sealed class SyncProgress(List<(int, int)> sink) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => sink.Add(value);
    }

    [Fact]
    public async Task Tools_view_model_cancels_cleanly_without_throwing()
    {
        using var box = new Ui111.Sandbox(Path.Combine(_dir, "cancel"), vaultOn: false);
        File.WriteAllText(Path.Combine(box.PlugDir, "908.lua"), "addappid(908)\n");
        var saves = new SaveBackupService(() => box.SteamRoot, Path.Combine(_dir, "cancel-saves"));
        string save = Path.Combine(box.SteamRoot, "userdata", "111", "908", "remote", "s.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "x");
        var vm = new BackupToolsViewModel(saves, box.Installer, box.AppList, box.Settings, box.Toast);

        vm.CancelBatchCommand.Execute(null);
        var batch = vm.BackupAllSavesCommand.ExecuteAsync(null);
        vm.CancelBatchCommand.Execute(null);
        await batch;

        vm.IsRunning.Should().BeFalse();
        vm.StatusFailed.Should().BeFalse();
    }
}
