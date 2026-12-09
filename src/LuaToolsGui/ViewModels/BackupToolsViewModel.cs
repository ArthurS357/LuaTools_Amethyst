using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// 1.11.0 backup tools shared by Games, Manage and Settings, Maintenance: the batch save backup of every installed
/// game, the "snapshot before changes" switch and the way into the Activity Center. One instance, so a batch started
/// from one page shows its progress on the other.
/// </summary>
public sealed partial class BackupToolsViewModel : ObservableObject
{
    private readonly SaveBackupService? _saves;
    private readonly LuaInstaller? _installer;
    private readonly SteamAppListCache? _appList;
    private readonly SettingsService? _settings;
    private readonly ToastService? _toast;
    private CancellationTokenSource? _cts;

    public BackupToolsViewModel(SaveBackupService? saves = null, LuaInstaller? installer = null,
        SteamAppListCache? appList = null, SettingsService? settings = null, ToastService? toast = null)
    {
        _saves = saves;
        _installer = installer;
        _appList = appList;
        _settings = settings;
        _toast = toast;
    }

    /// <summary>Set by App: opens the Activity Center overlay.</summary>
    public Action? OpenActivityCenter { get; set; }

    [RelayCommand]
    private void ShowActivityCenter() => OpenActivityCenter?.Invoke();

    /// <summary>Saved in settings.json; default off.</summary>
    public bool SnapshotBeforeChanges
    {
        get => _settings?.SnapshotBeforeChanges ?? false;
        set
        {
            if (_settings is null || _settings.SnapshotBeforeChanges == value) return;
            _settings.SnapshotBeforeChanges = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackupAllSavesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBatchCommand))]
    private bool _isRunning;

    /// <summary>0..100 for the progress bar.</summary>
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private bool _statusFailed;

    private bool CanStart() => !IsRunning && _saves is not null;
    private bool CanCancel() => IsRunning;

    /// <summary>Back up the saves of every game in stplug-in, named the way Manage names them.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task BackupAllSavesAsync()
    {
        if (_saves is null || IsRunning) return;
        IsRunning = true;
        Progress = 0;
        Status = null;
        StatusFailed = false;
        _cts = new CancellationTokenSource();
        try
        {
            var games = await Task.Run(() => (_installer?.InstalledAppIds() ?? [])
                .Order()
                .Select(id => (id, _appList?.GetName(id) ?? id.ToString(CultureInfo.InvariantCulture)))
                .ToList(), _cts.Token);
            ProgressText = string.Format(CultureInfo.CurrentCulture, Resources.Strings.SaveBatch_Progress, 0, games.Count);
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                Progress = p.Total == 0 ? 100 : p.Done * 100.0 / p.Total;
                ProgressText = string.Format(CultureInfo.CurrentCulture, Resources.Strings.SaveBatch_Progress, p.Done, p.Total);
            });
            var summary = await _saves.BackupManyAsync(games, progress, _cts.Token);
            Status = Describe(summary);
            StatusFailed = summary.Failed > 0;
            _toast?.Show(Resources.Strings.SaveBatch_Title, Status, error: summary.Failed > 0);
        }
        catch (OperationCanceledException)
        {
            Status = Describe(new SaveBatchSummary(0, 0, 0, 0, Cancelled: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"save backup: batch could not list games: {ex.GetType().Name}: {ex.Message}");
            StatusFailed = true;
            Status = LogSanitizer.SanitizePath(ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelBatch()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    internal static string Describe(SaveBatchSummary s) => string.Format(CultureInfo.CurrentCulture,
        s.Cancelled ? Resources.Strings.SaveBatch_Cancelled : Resources.Strings.SaveBatch_Done,
        s.Saved, s.NoSaves, s.InUse, s.Failed);
}
