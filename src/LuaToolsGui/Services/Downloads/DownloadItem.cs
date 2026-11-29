using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LuaToolsGui.Services.Downloads;

public enum DownloadStatus
{
    Queued,
    Downloading,
    /// <summary>Downloaded, waiting on the user's overwrite confirmation.</summary>
    AwaitingConfirmation,
    Installing,
    /// <summary>Depot download only: the user paused it. Not terminal — Resume picks it back up.</summary>
    Paused,
    /// <summary>Depot download only: re-hashing on-disk chunks after a resume, before bytes move again.</summary>
    Verifying,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>
/// A live row in the download queue: the job, its current phase, and its byte/speed/ETA metrics.
/// </summary>
/// <remarks>
/// Every mutable property is written on the WPF dispatcher by <see cref="DownloadQueue"/>, so bindings
/// never need to marshal. Speed and ETA are derived here rather than in the download services, because the
/// services only ever see one chunk at a time and have no notion of a sampling window.
/// </remarks>
public partial class DownloadItem : ObservableObject
{
    private readonly TaskCompletionSource<JobResult?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Sliding-window rate samples: (timestamp ticks, bytes read). Small ring, oldest trimmed by age.
    private readonly Queue<(long Ticks, long Bytes)> _samples = new();
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Shortest interval the rate will be divided by. Depot progress arrives once per COMPLETED FILE, so
    /// several concurrent files landing together produce samples milliseconds apart; dividing a burst by
    /// ~10ms is what would make the speed read in GB/s.
    /// </summary>
    private static readonly TimeSpan MinSpan = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Cap on retained samples. Sized to outlast <see cref="RateWindow"/> at the queue's 100ms progress
    /// throttle (~30 samples), so the count cap never silently shortens the window.
    /// </summary>
    private const int MaxSamples = 64;

    /// <summary>Injectable clock, so the rate window can be tested without waiting in real time.</summary>
    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    public DownloadItem(DownloadJob job)
    {
        Job = job;
        Cts = new CancellationTokenSource();
        EnqueuedAt = DateTimeOffset.Now;
    }

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public DownloadJob Job { get; }
    public DateTimeOffset EnqueuedAt { get; }
    internal CancellationTokenSource Cts { get; private set; }

    /// <summary>
    /// Set by <see cref="DownloadQueue.Pause"/> before it cancels the token, so the run loop can tell a
    /// pause from a real cancellation — both surface as an OperationCanceledException, but only one of them
    /// should settle the item.
    /// </summary>
    internal bool PauseRequested { get; set; }

    // No NeedsValidate flag here, unlike the shape this was ported from: a resume re-enters
    // DepotDownloaderService.DownloadDepotsAsync, which re-samples whether the output folder already
    // exists and passes -validate to the first unfinished depot on that basis. The interrupted depot is
    // re-hashed either way, and a second flag saying the same thing could only ever disagree with it.

    /// <summary>Swap in a fresh token source so a paused item can run again.</summary>
    internal void ResetCts()
    {
        try { Cts.Dispose(); } catch (ObjectDisposedException) { /* already disposed */ }
        Cts = new CancellationTokenSource();
    }

    /// <summary>
    /// Completes when the item reaches a terminal state, with the install result (null if it never got that
    /// far). NEVER faults. Inspect <see cref="Status"/> to distinguish failure from cancellation.
    /// </summary>
    /// <remarks>
    /// This is what the protocol/silent-install path and <see cref="PluginAddService"/> await in place of
    /// the old inline download-then-install chain. Without it, backgrounding the download would let App's
    /// post-silent-install shutdown fire while the download was still running.
    /// </remarks>
    public Task<JobResult?> Completion => _completion.Task;

    public string Title => Job.Title;
    public string SubTitle => Job.SubTitle;
    public string? CoverPath => Job.CoverPath;
    public long AppId => Job.AppId;

    /// <summary>DPI-aware frozen cover bitmap shared through <see cref="CoverCache"/> (decoded off the UI thread).</summary>
    [ObservableProperty] private ImageSource? _coverImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsRunning), nameof(StatusLabel),
        nameof(CanCancel), nameof(CanRetry), nameof(CanRemove), nameof(CanReorder),
        nameof(ShowProgress), nameof(NeedsAction), nameof(RateLabel), nameof(EtaLabel),
        nameof(CanPause), nameof(CanResume))]
    private DownloadStatus _status = DownloadStatus.Queued;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Percent), nameof(SizeLabel))]
    private long _bytesRead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Percent), nameof(SizeLabel), nameof(IsIndeterminate))]
    private long? _totalBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateLabel))]
    private double _bytesPerSecond;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EtaLabel))]
    private TimeSpan? _eta;

    /// <summary>Error text, or the install status line once finished.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    /// <summary>Extra sub-line while running, e.g. a depot job's "Depot 3 of 12 · Downloading".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    private string? _detail;

    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);

    /// <summary>
    /// Depot ids this job already finished. Resume skips them outright rather than re-hashing tens of GB.
    /// In-memory only: a <see cref="DownloadJob"/> holds delegates and is not serializable, so a paused item
    /// does not survive an app restart (same as every other in-flight item).
    /// </summary>
    internal HashSet<long> CompletedDepots { get; } = [];

    /// <summary>A copy of the finished-depot list, safe to read while the download is still running.</summary>
    public IReadOnlyCollection<long> CompletedDepotsSnapshot()
    {
        lock (CompletedDepots) return [.. CompletedDepots];
    }

    /// <summary>
    /// Files the downloader reported creating (its "Pre-allocating" lines), so a cancel can delete exactly
    /// those and nothing else.
    /// </summary>
    /// <remarks>
    /// Accumulates across pause/resume because the item outlives both — a resumed run only pre-allocates
    /// what is still missing, so the earlier run's paths would otherwise be forgotten and left on disk. Not
    /// persisted: after an app restart the list is empty and cancel simply has less to clean, which is the
    /// safe direction to fail in.
    /// </remarks>
    internal HashSet<string> CreatedFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    // The set is filled from the child process's stdout thread while the UI may be reading it, so both
    // accessors below take the same lock the writer does. Exposing the set itself would put that
    // obligation on every caller.

    /// <summary>How many files the running download has reported creating.</summary>
    public int CreatedFilesCount { get { lock (CreatedFiles) return CreatedFiles.Count; } }

    /// <summary>A copy of the created-file list, safe to enumerate while the download is still writing.</summary>
    public IReadOnlyCollection<string> CreatedFilesSnapshot()
    {
        lock (CreatedFiles) return [.. CreatedFiles];
    }

    private string? _installedPath;

    /// <summary>
    /// What "Show in folder" opens: the file this job installed, or the folder it downloaded into.
    /// </summary>
    /// <remarks>
    /// The <see cref="DownloadJob.OutputPath"/> fallback is deliberate — a depot job knows its folder from
    /// the moment it is created, so the action works while the download is still running, not only once it
    /// finishes.
    /// </remarks>
    public string? RevealPath => _installedPath ?? Job.OutputPath;

    /// <summary>Copying "App ID: 0" is not worth offering.</summary>
    public bool CanCopyAppId => AppId > 0;

    public bool CanShowInFolder => !string.IsNullOrWhiteSpace(RevealPath);

    /// <summary>
    /// Record where the install landed, from the job's <see cref="JobResult"/>.
    /// </summary>
    /// <remarks>
    /// Must be called BEFORE the history entry is built: <see cref="DownloadHistoryEntry.From"/> reads this
    /// off the item, and <c>DownloadQueue.Finish</c> inserts the history row before it settles the result.
    /// </remarks>
    internal void RecordInstalledPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return; // keep the OutputPath fallback rather than blanking it
        _installedPath = path;
        OnPropertyChanged(nameof(RevealPath));
        OnPropertyChanged(nameof(CanShowInFolder));
    }

    public bool IsIndeterminate => TotalBytes is not > 0;
    public double Percent => TotalBytes is > 0 ? BytesRead * 100d / TotalBytes.Value : 0;

    // Paused/Verifying are non-terminal, so they count as active: the item keeps its Cancel button, is
    // never auto-dismissed, and is recorded as cancelled if the app shuts down while it sits there.
    public bool IsActive => Status is DownloadStatus.Queued or DownloadStatus.Downloading
        or DownloadStatus.AwaitingConfirmation or DownloadStatus.Installing
        or DownloadStatus.Paused or DownloadStatus.Verifying;

    public bool IsRunning => Status is DownloadStatus.Downloading or DownloadStatus.Installing
        or DownloadStatus.Verifying;

    public bool ShowProgress => Status is DownloadStatus.Downloading or DownloadStatus.Installing
        or DownloadStatus.Paused or DownloadStatus.Verifying;

    public bool NeedsAction => Status is DownloadStatus.AwaitingConfirmation;
    public bool CanCancel => IsActive;
    public bool CanRetry => Status is DownloadStatus.Failed or DownloadStatus.Cancelled;
    public bool CanRemove => !IsActive;

    /// <summary>Reordering only means anything before the item starts; priority is its index in the queue.</summary>
    public bool CanReorder => Status is DownloadStatus.Queued;

    // Pause/Resume exist only for depot downloads: they are the only job kind whose progress survives the
    // process being killed, because the bytes are already on disk and the tool can re-validate them.
    // Verifying counts too: re-hashing a large depot can run for minutes, and losing the Pause button for
    // exactly that stretch is when you would most want it. Pausing a verify is safe — validation only
    // reads, and Resume re-validates from scratch anyway.
    public bool CanPause => Status is (DownloadStatus.Downloading or DownloadStatus.Verifying)
        && Job.Kind is DownloadKind.Depot;

    public bool CanResume => Status is DownloadStatus.Paused;

    public string StatusLabel => Status switch
    {
        DownloadStatus.Queued => Resources.Strings.Downloads_Status_Queued,
        DownloadStatus.Downloading => Resources.Strings.Downloads_Status_Downloading,
        DownloadStatus.AwaitingConfirmation => Resources.Strings.Downloads_Status_AwaitingConfirm,
        DownloadStatus.Installing => Resources.Strings.Downloads_Status_Installing,
        DownloadStatus.Paused => Resources.Strings.Downloads_Status_Paused,
        DownloadStatus.Verifying => Resources.Strings.Downloads_Status_Verifying,
        DownloadStatus.Completed => Resources.Strings.Downloads_Status_Completed,
        DownloadStatus.Failed => Resources.Strings.Downloads_Status_Failed,
        _ => Resources.Strings.Downloads_Status_Cancelled,
    };

    /// <summary>"412 MB of 1.4 GB", or just "412 MB" when the total length is unknown.</summary>
    public string SizeLabel
    {
        get
        {
            if (BytesRead <= 0 && TotalBytes is not > 0) return "";
            return TotalBytes is > 0
                ? string.Format(CultureInfo.CurrentCulture, Resources.Strings.Downloads_Of,
                    ByteSize.Format(BytesRead), ByteSize.Format(TotalBytes.Value))
                : ByteSize.Format(BytesRead);
        }
    }

    public string RateLabel => Status is DownloadStatus.Downloading ? ByteSize.Rate(BytesPerSecond) : "";

    public string EtaLabel
    {
        get
        {
            if (Status is not DownloadStatus.Downloading || Eta is not { } eta) return "";
            string d = ByteSize.Duration(eta);
            return d.Length == 0
                ? ""
                : string.Format(CultureInfo.CurrentCulture, Resources.Strings.Downloads_Eta, d);
        }
    }

    /// <summary>
    /// Fold one progress reading in and recompute rate/ETA. Called on the dispatcher from the queue's
    /// throttled pump, NOT once per network chunk.
    /// </summary>
    internal void ApplySample(long bytesRead, long? total)
    {
        BytesRead = bytesRead;
        TotalBytes = total;

        long now = UtcNow().Ticks;
        _samples.Enqueue((now, bytesRead));

        while (_samples.Count > MaxSamples) _samples.Dequeue();

        // Drop stale samples, but keep at least TWO and keep the measured span meaningful.
        //
        // Both floors exist because depot progress is reported once per completed file, not per chunk:
        //   * without the two-sample floor, any gap longer than the window trims everything but the newest
        //     reading, hits the "< 2" return below, and leaves the speed frozen at a stale value forever —
        //     a single multi-GB file can report nothing for minutes;
        //   * without the span floor, several concurrent files completing together leave two samples
        //     milliseconds apart, and dividing by that reads as multiple GB/s.
        while (_samples.Count > 2
               && now - _samples.Peek().Ticks > RateWindow.Ticks
               && now - _samples.ElementAt(1).Ticks >= MinSpan.Ticks)
            _samples.Dequeue();

        if (_samples.Count < 2) return; // the very first reading: nothing to measure against yet

        var (oldTicks, oldBytes) = _samples.Peek();
        double seconds = (now - oldTicks) / (double)TimeSpan.TicksPerSecond;

        // Too soon to say anything honest. Keep the previous figure rather than publish a spike.
        if (seconds < MinSpan.TotalSeconds) return;

        double rate = (bytesRead - oldBytes) / seconds;
        BytesPerSecond = rate;
        Eta = rate > 0 && total is > 0 && total.Value > bytesRead
            ? TimeSpan.FromSeconds((total.Value - bytesRead) / rate)
            : null;
    }

    /// <summary>Clear the rate window so a retry does not inherit the previous attempt's samples.</summary>
    internal void ResetMetrics()
    {
        _samples.Clear();
        BytesRead = 0;
        TotalBytes = null;
        BytesPerSecond = 0;
        Eta = null;
        Message = null;
    }

    /// <summary>Settle <see cref="Completion"/>. Idempotent: a retry re-enqueues a NEW item.</summary>
    internal void SettleCompletion(JobResult? result) => _completion.TrySetResult(result);
}
