using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// The Downloads page. A thin projection over <see cref="DownloadQueue"/>: it holds no download state of
/// its own, so the queue stays the single source of truth for every entry point (Add, Depots, the store
/// plugin and the HTTP bridge).
/// </summary>
public sealed partial class DownloadsViewModel : ObservableObject, IDisposable
{
    private readonly DownloadQueue _queue;
    private readonly ToastService _toast;
    private readonly CoverCache? _covers;
    private readonly ConcurrentDictionary<string, byte> _cancellingIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _resolvingCoverIds = new(StringComparer.Ordinal);
    private bool _hasItems;
    private bool _hasHistory;
    private bool _isEmpty;
    private bool _isConfirmingClear;
    private bool _disposed;

    public DownloadsViewModel(DownloadQueue queue, ToastService toast, CoverCache? covers = null)
    {
        _queue = queue;
        _toast = toast;
        _covers = covers;

        _hasItems = _queue.Items.Count > 0;
        _hasHistory = _queue.History.Count > 0;
        _isEmpty = !_hasItems && !_hasHistory;

        _queue.Items.CollectionChanged += OnQueueCollectionChanged;
        _queue.History.CollectionChanged += OnQueueCollectionChanged;
        _queue.StateChanged += RaiseCounts;
    }

    /// <summary>Bound directly by the view: <c>Queue.Items</c> and <c>Queue.History</c>.</summary>
    public DownloadQueue Queue => _queue;

    /// <summary>Set by App: jump to the page that owns an item's pending confirmation.</summary>
    public Action<DownloadItem>? RevealItem { get; set; }

    /// <summary>Set by App (or a test) to show the app's dark confirmation dialog; null fails closed.</summary>
    public Func<ConfirmRequest, bool>? Confirm { get; set; }

    public bool HasItems => _hasItems;
    public bool HasHistory => _hasHistory;
    public bool IsEmpty => _isEmpty;

    private bool Ask(ConfirmRequest request) => Confirm?.Invoke(request) == true;

    private void OnQueueCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RaiseCounts();

    private void RaiseCounts()
    {
        bool hasItems = _queue.Items.Count > 0;
        bool hasHistory = _queue.History.Count > 0;
        bool isEmpty = !hasItems && !hasHistory;

        if (hasItems != _hasItems)
        {
            _hasItems = hasItems;
            OnPropertyChanged(nameof(HasItems));
        }
        if (hasHistory != _hasHistory)
        {
            _hasHistory = hasHistory;
            OnPropertyChanged(nameof(HasHistory));
        }
        if (isEmpty != _isEmpty)
        {
            _isEmpty = isEmpty;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    /// <summary>Resolve a queue row's cover bitmap off the UI thread, sharing <see cref="CoverCache"/>'s LRU.</summary>
    public void ResolveCover(DownloadItem? item)
    {
        if (item is null || item.CoverImage is not null || string.IsNullOrWhiteSpace(item.CoverPath))
            return;

        if (_covers is not null && item.AppId > 0 && _covers.TryGetDecoded(item.AppId) is { } cached)
        {
            item.CoverImage = cached;
            return;
        }

        if (!_resolvingCoverIds.TryAdd(item.Id, 0))
            return;

        _ = DecodeCoverAsync(item);
    }

    private async Task DecodeCoverAsync(DownloadItem item)
    {
        try
        {
            string? path = item.CoverPath;
            if (string.IsNullOrWhiteSpace(path)) return;

            ImageSource? decoded = _covers is not null && item.AppId > 0
                ? _covers.TryGetDecoded(item.AppId) ?? await Task.Run(() => _covers.GetOrDecode(item.AppId, path))
                : await Task.Run(() => CoverCache.DecodeCoverFile(path));

            if (decoded is not null)
                OnUi(() => item.CoverImage = decoded);
        }
        finally
        {
            _resolvingCoverIds.TryRemove(item.Id, out _);
        }
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    // ── Queue row actions ────────────────────────────────────────────

    /// <summary>
    /// Cancel an item. A depot download that has already written to disk settles immediately and then
    /// asks via the dark confirm dialog whether to remove the created partial files.
    /// </summary>
    /// <remarks>
    /// Only depot downloads prompt: they are the only kind that writes a folder rather than a staged file
    /// the queue already cleans up. And only when the downloader actually used that folder, which
    /// <see cref="DepotDownloaderService.HasDownloadedContent"/> establishes from its own marker — the
    /// output directory is user-chosen and may hold unrelated files.
    /// </remarks>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CancelAsync(DownloadItem? item)
    {
        if (item is null || !item.IsActive || !_cancellingIds.TryAdd(item.Id, 0))
            return;

        RefreshCommand.NotifyCanExecuteChanged();
        try
        {
            string? outDir = item.Job.OutputPath;
            if (item.Job.Kind is not DownloadKind.Depot
                || !DepotDownloaderService.HasDownloadedContent(outDir))
            {
                _queue.Cancel(item);
                return;
            }

            int createdBeforeCancel = item.CreatedFilesCount;
            _queue.Cancel(item);

            // Wait for the child process to release pre-allocated file handles before offering cleanup.
            await item.Completion;

            // The cancel can lose the race to a finish: a Completed (or Failed) depot is not a partial
            // download, and offering to delete it would wipe a game the user just got.
            if (item.Status != DownloadStatus.Cancelled || !DepotDownloaderService.HasDownloadedContent(outDir))
                return;

            var snapshot = item.CreatedFilesSnapshot();
            int count = Math.Max(createdBeforeCancel, snapshot.Count);
            var request = new ConfirmRequest(
                Title: Resources.Strings.Builds_Depot_CleanUp_Title,
                Body: string.Format(CultureInfo.CurrentCulture,
                    Resources.Strings.Builds_Depot_CleanUp_Body, count, outDir),
                ConfirmText: Resources.Strings.Cleanup_Action_Confirm,
                IsDanger: true,
                Heading: item.Title,
                Caption: outDir);

            if (Ask(request) && !DepotDownloaderService.TryDeleteCreatedFiles(outDir, snapshot))
                _toast.Show(Resources.Strings.Builds_Depot_CleanUp_Title,
                    Resources.Strings.Builds_Depot_CleanUp_Failed, error: true);
        }
        finally
        {
            _cancellingIds.TryRemove(item.Id, out _);
            RefreshCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void Retry(DownloadItem? item)
    {
        if (item is null || !item.CanRetry || !_queue.Items.Contains(item)) return;
        _queue.Retry(item);
    }

    /// <summary>Depot downloads only — see <see cref="DownloadItem.CanPause"/>.</summary>
    [RelayCommand]
    private void Pause(DownloadItem? item)
    {
        if (item is null || !item.CanPause) return;
        _queue.Pause(item);
    }

    [RelayCommand]
    private void Resume(DownloadItem? item)
    {
        if (item is null || !item.CanResume) return;
        _queue.Resume(item);
    }

    [RelayCommand]
    private void Remove(DownloadItem? item)
    {
        if (item is null || !item.CanRemove || !_queue.Items.Contains(item)) return;
        _queue.Remove(item);
    }

    [RelayCommand]
    private void MoveUp(DownloadItem? item)
    {
        if (item is null || !item.CanReorder) return;
        _queue.Move(item, -1);
    }

    [RelayCommand]
    private void MoveDown(DownloadItem? item)
    {
        if (item is null || !item.CanReorder) return;
        _queue.Move(item, +1);
    }

    /// <summary>Jump to the page that can resolve this item (e.g. the pending overwrite confirmation).</summary>
    [RelayCommand]
    private void Review(DownloadItem? item)
    {
        if (item is null) return;
        item.Job.OnReveal?.Invoke();
        RevealItem?.Invoke(item);
    }

    // ── Context-menu actions ─────────────────────────────────────────
    // Two commands per action because RelayCommand is typed and the queue and the history list bind
    // different row types. Both funnel into the same pair of helpers so the behaviour cannot diverge.

    [RelayCommand]
    private void CopyAppId(DownloadItem? item)
    {
        if (item is not null && item.CanCopyAppId) CopyId(item.AppId);
    }

    [RelayCommand]
    private void CopyHistoryAppId(DownloadHistoryEntry? entry)
    {
        if (entry is not null && entry.CanCopyAppId) CopyId(entry.AppId);
    }

    [RelayCommand]
    private void ShowInFolder(DownloadItem? item)
    {
        if (item is not null) Show(item.RevealPath);
    }

    [RelayCommand]
    private void ShowHistoryInFolder(DownloadHistoryEntry? entry)
    {
        if (entry is not null) Show(entry.Record.RevealPath);
    }

    private void CopyId(long appId)
    {
        try { Clipboard.SetText(appId.ToString(CultureInfo.InvariantCulture)); }
        catch (ExternalException)
        {
            // Another process holds the clipboard open. Nothing was copied, so say so rather than letting
            // the user paste whatever was there before and think it worked.
            _toast.Show(Resources.Strings.Downloads_Action_CopyAppId,
                Resources.Strings.Downloads_Err_ClipboardBusy, error: true);
        }
    }

    /// <summary>
    /// Open the install location.
    /// </summary>
    /// <remarks>
    /// Existence is re-checked rather than trusted: the path was recorded when the job finished, it is read
    /// back out of cache.json on a later run, and the user can have deleted or moved it since. Only a
    /// FILE is ever revealed and only a DIRECTORY is ever opened — the recorded string is never handed to
    /// the shell as-is, so a cache.json that had been tampered with cannot turn this into "run that".
    /// </remarks>
    private void Show(string? path)
    {
        try
        {
            // Fully qualified only: the shell resolves a relative path against System32 (ShellOpenStartInfo),
            // not against the directory the Exists checks below used.
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path))
            {
                if (File.Exists(path)) { SteamService.RevealInExplorer(path); return; }
                if (Directory.Exists(path)) { SteamService.OpenUrl(path); return; }
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // The shell refused to start. Fall through to the same notice a missing path gets.
        }

        _toast.Show(Resources.Strings.Downloads_Action_ShowInFolder,
            string.Format(CultureInfo.CurrentCulture, Resources.Strings.Downloads_Err_PathMissing,
                path ?? ""), error: true);
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private void Refresh() => RaiseCounts();

    private bool CanRefresh() => !_isConfirmingClear && _cancellingIds.IsEmpty;

    // ── History ──────────────────────────────────────────────────────

    [RelayCommand]
    private void ClearHistory()
    {
        if (_isConfirmingClear || _queue.History.Count == 0) return;
        _isConfirmingClear = true;
        RefreshCommand.NotifyCanExecuteChanged();
        try
        {
            var request = new ConfirmRequest(
                Title: Resources.Strings.Downloads_Action_ClearHistory,
                Body: string.Format(CultureInfo.CurrentCulture,
                    Resources.Strings.Downloads_ClearHistory_Confirm, _queue.History.Count),
                ConfirmText: Resources.Strings.Downloads_Action_ClearHistory,
                IsDanger: true);

            if (Ask(request))
                _queue.ClearHistory();
        }
        finally
        {
            _isConfirmingClear = false;
            RefreshCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Remove one history row. No confirmation: it deletes a record, not a download, and prompting per row
    /// would be tedious. The bulk Clear above does confirm, because it cannot be undone.
    /// </summary>
    [RelayCommand]
    private void RemoveHistoryEntry(DownloadHistoryEntry? entry)
    {
        if (entry is null || !_queue.History.Contains(entry)) return;
        _queue.RemoveHistory(entry);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.Items.CollectionChanged -= OnQueueCollectionChanged;
        _queue.History.CollectionChanged -= OnQueueCollectionChanged;
        _queue.StateChanged -= RaiseCounts;
    }
}
