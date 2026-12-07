using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// Coordinates the 100% offline local health scan (Steam build × AmethystTool v1.8.1 × engine logs),
/// the Settings → Maintenance status card, and the completion pop-up overlay.
/// </summary>
public sealed partial class HealthScanViewModel : ObservableObject, IDisposable
{
    private readonly AmethystHealthScanService? _scanner;
    private readonly SettingsService? _settings;
    private readonly ToastService? _toast;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private bool _disposed;

    public HealthScanViewModel(
        AmethystHealthScanService scanner,
        SettingsService settings,
        ToastService toast)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(toast);

        _scanner = scanner;
        _settings = settings;
        _toast = toast;
        _showPopupWhenHealthyOnStartup = settings.HealthScanShowPopupWhenHealthy;
    }

    /// <summary>Fallback constructor for tests constructing <see cref="MainViewModel"/> without a scanner.</summary>
    internal HealthScanViewModel()
    {
    }

    public Action? NavigateToMaintenance { get; set; }
    public Action? NavigateToReinstallEngine { get; set; }

    /// <summary>Raised on the caller context right before a manual scan disables trigger controls.</summary>
    public event EventHandler? ScanStarting;

    [ObservableProperty] private bool _isOverlayOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanScan))]
    [NotifyPropertyChangedFor(nameof(CanAcceptSteamBaseline))]
    [NotifyPropertyChangedFor(nameof(ScanButtonText))]
    [NotifyPropertyChangedFor(nameof(OverallStatusLabel))]
    [NotifyPropertyChangedFor(nameof(OverallStatusBrushKey))]
    [NotifyPropertyChangedFor(nameof(LastScanLabel))]
    [NotifyCanExecuteChangedFor(nameof(RunManualScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(AcceptSteamBaselineCommand))]
    private bool _isScanning;

    public bool CanScan => !IsScanning && _scanner is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyPropertyChangedFor(nameof(OverallStatus))]
    [NotifyPropertyChangedFor(nameof(OverallStatusLabel))]
    [NotifyPropertyChangedFor(nameof(OverallStatusBrushKey))]
    [NotifyPropertyChangedFor(nameof(OverallSummaryText))]
    [NotifyPropertyChangedFor(nameof(LastScanLabel))]
    [NotifyPropertyChangedFor(nameof(SteamCheck))]
    [NotifyPropertyChangedFor(nameof(EngineCheck))]
    [NotifyPropertyChangedFor(nameof(LogsCheck))]
    [NotifyPropertyChangedFor(nameof(SteamBrushKey))]
    [NotifyPropertyChangedFor(nameof(EngineBrushKey))]
    [NotifyPropertyChangedFor(nameof(LogsBrushKey))]
    [NotifyPropertyChangedFor(nameof(SteamState))]
    [NotifyPropertyChangedFor(nameof(EngineState))]
    [NotifyPropertyChangedFor(nameof(LogsState))]
    [NotifyPropertyChangedFor(nameof(ShowAcceptSteamBaseline))]
    [NotifyPropertyChangedFor(nameof(CanAcceptSteamBaseline))]
    [NotifyPropertyChangedFor(nameof(ShowReinstallAction))]
    [NotifyPropertyChangedFor(nameof(ShowMaintenanceAction))]
    [NotifyCanExecuteChangedFor(nameof(AcceptSteamBaselineCommand))]
    private AmethystHealthReport? _lastReport;

    /// <summary>
    /// Persisted preference: when true, the startup scan opens the completion pop-up even when healthy.
    /// Defaults to false so normal launches stay quiet unless Steam updated or a failure is found.
    /// </summary>
    [ObservableProperty] private bool _showPopupWhenHealthyOnStartup;

    partial void OnShowPopupWhenHealthyOnStartupChanged(bool value)
    {
        if (_settings is not null)
            _settings.HealthScanShowPopupWhenHealthy = value;
    }

    public bool HasReport => LastReport is not null;

    public HealthOverallStatus? OverallStatus => LastReport?.OverallStatus;

    public string ScanButtonText => IsScanning
        ? Resources.Strings.Health_Btn_Scanning
        : Resources.Strings.Health_Btn_ScanNow;

    public string OverallStatusLabel => IsScanning
        ? Resources.Strings.Health_Status_Scanning
        : LastReport?.OverallStatus switch
        {
            HealthOverallStatus.Healthy => Resources.Strings.Health_Status_Healthy,
            HealthOverallStatus.SteamUpdated => Resources.Strings.Health_Status_SteamUpdated,
            HealthOverallStatus.Attention => Resources.Strings.Health_Status_Attention,
            HealthOverallStatus.Critical => Resources.Strings.Health_Status_Critical,
            _ => Resources.Strings.Health_Status_NotScanned,
        };

    public string OverallStatusBrushKey => IsScanning
        ? "AccentBrush"
        : LastReport?.OverallStatus switch
        {
            HealthOverallStatus.Healthy => "SuccessTextBrush",
            HealthOverallStatus.SteamUpdated => "WarningBrush",
            HealthOverallStatus.Attention => "WarningBrush",
            HealthOverallStatus.Critical => "DangerBrush",
            _ => "TextMutedBrush",
        };

    public string OverallSummaryText => LastReport switch
    {
        null => string.Empty,
        { OverallStatus: HealthOverallStatus.Healthy, IsBaselineFirstRun: true } =>
            Resources.Strings.Health_Summary_HealthyFirstRun,
        { OverallStatus: HealthOverallStatus.Healthy } =>
            Resources.Strings.Health_Summary_Healthy,
        { OverallStatus: HealthOverallStatus.SteamUpdated } r =>
            string.Format(
                Resources.Strings.Health_Summary_SteamUpdated,
                r.PreviousSteamVersion ?? "?",
                r.CurrentSteamVersion ?? "?"),
        { OverallStatus: HealthOverallStatus.Attention } =>
            Resources.Strings.Health_Summary_Attention,
        _ => Resources.Strings.Health_Summary_Critical,
    };

    public string LastScanLabel => IsScanning
        ? Resources.Strings.Health_Status_Scanning
        : LastReport is { ScannedAt: var dt }
            ? string.Format(
                Resources.Strings.Health_LastScan_At,
                dt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : Resources.Strings.Health_LastScan_Never;

    public HealthCheckItem? SteamCheck => LastReport?.SteamCheck;
    public HealthCheckItem? EngineCheck => LastReport?.EngineCheck;
    public HealthCheckItem? LogsCheck => LastReport?.LogsCheck;

    public HealthCheckState? SteamState => LastReport?.SteamCheck.State;
    public HealthCheckState? EngineState => LastReport?.EngineCheck.State;
    public HealthCheckState? LogsState => LastReport?.LogsCheck.State;

    public string SteamBrushKey => BrushKeyFor(SteamState);
    public string EngineBrushKey => BrushKeyFor(EngineState);
    public string LogsBrushKey => BrushKeyFor(LogsState);

    public bool ShowAcceptSteamBaseline => LastReport?.CanAcceptSteamBaseline == true;
    public bool CanAcceptSteamBaseline => ShowAcceptSteamBaseline && !IsScanning;
    public bool ShowReinstallAction => LastReport?.CanReinstallEngine == true;
    public bool ShowMaintenanceAction => LastReport is { OverallStatus: not HealthOverallStatus.Healthy };

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task RunManualScanAsync(CancellationToken ct)
    {
        if (_scanner is null || _disposed) return;

        bool acquired = false;
        try
        {
            await _scanGate.WaitAsync(ct);
            acquired = true;
            await OnUiAsync(() =>
            {
                ScanStarting?.Invoke(this, EventArgs.Empty);
                IsScanning = true;
            });

            AmethystHealthReport report = await _scanner.ScanAsync(ct);
            await OnUiAsync(() =>
            {
                LastReport = report;
                IsOverlayOpen = true;
            });
        }
        catch (OperationCanceledException) { /* cancelled by caller */ }
        catch (ObjectDisposedException) { /* shutting down */ }
        catch (Exception ex)
        {
            AppLog.Log($"health-scan: manual scan failed: {ex.GetType().Name}: {ex.Message}");
            try
            {
                await OnUiAsync(() => _toast?.Show(
                    Resources.Strings.Health_Card_Title,
                    string.Format(Resources.Strings.Health_Scan_Failed, ex.Message),
                    error: true));
            }
            catch (OperationCanceledException) { /* shutting down */ }
        }
        finally
        {
            if (acquired)
            {
                try { await OnUiAsync(() => IsScanning = false); }
                catch (OperationCanceledException) { /* shutting down */ }
                finally
                {
                    if (!_disposed)
                        _scanGate.Release();
                }
            }
        }
    }

    public async Task RunStartupScanAsync(Func<bool>? isBlockedByModal = null, CancellationToken ct = default)
    {
        if (_scanner is null || _disposed) return;

        bool acquired = false;
        try
        {
            if (!await _scanGate.WaitAsync(0, ct)) return;
            acquired = true;

            await OnUiAsync(() => IsScanning = true);
            AmethystHealthReport report = await _scanner.ScanAsync(ct);
            await OnUiAsync(() =>
            {
                LastReport = report;
                if (HealthScanPopupPolicy.ShouldShowPopup(
                        HealthScanTrigger.Startup,
                        report.OverallStatus,
                        ShowPopupWhenHealthyOnStartup)
                    && !(isBlockedByModal?.Invoke() ?? false))
                {
                    IsOverlayOpen = true;
                }
            });
        }
        catch (OperationCanceledException) { /* shutdown or cancelled */ }
        catch (ObjectDisposedException) { /* shutting down */ }
        catch (Exception ex)
        {
            AppLog.Log($"health-scan: startup scan failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (acquired)
            {
                try { await OnUiAsync(() => IsScanning = false); }
                catch (OperationCanceledException) { /* shutting down */ }
                finally
                {
                    if (!_disposed)
                        _scanGate.Release();
                }
            }
        }
    }

    [RelayCommand]
    private void OpenLastReport()
    {
        if (HasReport)
            IsOverlayOpen = true;
    }

    [RelayCommand]
    private void CloseOverlay() => IsOverlayOpen = false;

    [RelayCommand(CanExecute = nameof(CanAcceptSteamBaseline))]
    private async Task AcceptSteamBaselineAsync(CancellationToken ct)
    {
        if (_scanner is null || _disposed) return;

        bool acquired = false;
        try
        {
            await _scanGate.WaitAsync(ct);
            acquired = true;
            await OnUiAsync(() => IsScanning = true);
            bool saved = await _scanner.AcceptCurrentSteamBaselineAsync(ct);
            if (!saved)
            {
                await OnUiAsync(() => _toast?.Show(
                    Resources.Strings.Health_Card_Title,
                    Resources.Strings.Health_Baseline_Failed,
                    error: true));
                return;
            }

            AmethystHealthReport report = await _scanner.ScanAsync(ct);
            await OnUiAsync(() =>
            {
                LastReport = report;
                _toast?.Show(
                    Resources.Strings.Health_Card_Title,
                    Resources.Strings.Health_Baseline_Confirmed);
            });
        }
        catch (OperationCanceledException) { /* cancelled */ }
        catch (ObjectDisposedException) { /* shutting down */ }
        catch (Exception ex)
        {
            AppLog.Log($"health-scan: accept baseline failed: {ex.GetType().Name}: {ex.Message}");
            try
            {
                await OnUiAsync(() => _toast?.Show(
                    Resources.Strings.Health_Card_Title,
                    Resources.Strings.Health_Baseline_Failed,
                    error: true));
            }
            catch (OperationCanceledException) { /* shutting down */ }
        }
        finally
        {
            if (acquired)
            {
                try { await OnUiAsync(() => IsScanning = false); }
                catch (OperationCanceledException) { /* shutting down */ }
                finally
                {
                    if (!_disposed)
                        _scanGate.Release();
                }
            }
        }
    }

    [RelayCommand]
    private void GoToMaintenance()
    {
        IsOverlayOpen = false;
        NavigateToMaintenance?.Invoke();
    }

    [RelayCommand]
    private void GoToReinstallEngine()
    {
        IsOverlayOpen = false;
        NavigateToReinstallEngine?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _scanGate.Dispose();
    }

    private static string BrushKeyFor(HealthCheckState? state) => state switch
    {
        HealthCheckState.Healthy => "SuccessTextBrush",
        HealthCheckState.Warning => "WarningBrush",
        HealthCheckState.Critical => "DangerBrush",
        _ => "TextMutedBrush",
    };

    private static Task OnUiAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            action();
            return Task.CompletedTask;
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return Task.CompletedTask;

        if (dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(action).Task;
    }
}
