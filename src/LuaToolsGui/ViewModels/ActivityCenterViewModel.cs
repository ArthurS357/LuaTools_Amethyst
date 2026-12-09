using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public sealed class ActivityRowViewModel(ActivityEntry entry)
{
    public ActivityEntry Entry { get; } = entry;
    public string WhenText { get; } = entry.When.ToString("g");
    public string Message => Entry.Message;
    public bool IsError => Entry.Category == ActivityCategory.Errors;
    public string CategoryLabel => ActivityCenterViewModel.Label(Entry.Category);
}

/// <summary>
/// The Activity Center overlay (title bar button, Settings, Ctrl+P): the recent timeline read from the app log
/// with a category filter, and the sanitized local diagnostic export.
/// </summary>
public sealed partial class ActivityCenterViewModel : ObservableObject
{
    private readonly string _logPath;
    private readonly string _exportFolder;
    private IReadOnlyList<ActivityEntry> _all = [];
    private int _loadVersion;

    public ActivityCenterViewModel() : this(AppLog.FilePath, Path.Combine(AppDataMigrator.CurrentDirectory, "diagnostics")) { }

    internal ActivityCenterViewModel(string logPath, string exportFolder)
    {
        _logPath = logPath;
        _exportFolder = exportFolder;
    }

    public ObservableCollection<ActivityRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private bool _statusFailed;
    [ObservableProperty] private string? _lastExportPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFilter), nameof(IsBackupsFilter), nameof(IsInstallsFilter),
        nameof(IsRemovalsFilter), nameof(IsHealthFilter), nameof(IsErrorsFilter))]
    private ActivityCategory? _filter;

    public bool IsAllFilter { get => Filter is null; set { if (value) Filter = null; } }
    public bool IsBackupsFilter { get => Filter == ActivityCategory.Backups; set { if (value) Filter = ActivityCategory.Backups; } }
    public bool IsInstallsFilter { get => Filter == ActivityCategory.Installs; set { if (value) Filter = ActivityCategory.Installs; } }
    public bool IsRemovalsFilter { get => Filter == ActivityCategory.Removals; set { if (value) Filter = ActivityCategory.Removals; } }
    public bool IsHealthFilter { get => Filter == ActivityCategory.Health; set { if (value) Filter = ActivityCategory.Health; } }
    public bool IsErrorsFilter { get => Filter == ActivityCategory.Errors; set { if (value) Filter = ActivityCategory.Errors; } }

    public bool IsEmpty => !IsLoading && Rows.Count == 0;
    public string CountText => string.Format(Strings.Activity_Count, Rows.Count);

    internal static string Label(ActivityCategory category) => category switch
    {
        ActivityCategory.Backups => Strings.Activity_Filter_Backups,
        ActivityCategory.Installs => Strings.Activity_Filter_Installs,
        ActivityCategory.Removals => Strings.Activity_Filter_Removals,
        ActivityCategory.Health => Strings.Activity_Filter_Health,
        _ => Strings.Activity_Filter_Errors,
    };

    partial void OnFilterChanged(ActivityCategory? value) => ApplyFilter();

    /// <summary>Set by the shell: false while another modal (onboarding, health scan, palette, a page overlay) is up,
    /// so the title bar button cannot open this overlay underneath it.</summary>
    internal Func<bool>? CanOpen { get; set; }

    [RelayCommand]
    public async Task OpenAsync()
    {
        if (IsOpen || !(CanOpen?.Invoke() ?? true)) return;
        IsOpen = true;
        await LoadAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    public async Task LoadAsync()
    {
        int version = ++_loadVersion;
        IsLoading = true;
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            var entries = await Task.Run(() => ActivityLog.Read(_logPath));
            if (version != _loadVersion) return;
            _all = entries;
        }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
        }
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var entry in _all)
            if (Filter is null || entry.Category == Filter)
                Rows.Add(new ActivityRowViewModel(entry));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        try
        {
            string path = await Task.Run(() =>
                DiagnosticReport.Write(_exportFolder, _logPath, AppVersion.Current.ToString(), DateTime.Now));
            LastExportPath = path;
            Status = string.Format(Strings.Activity_Exported, LogSanitizer.SanitizePath(path));
            StatusFailed = false;
            AppLog.Log($"diagnostics: exported {Path.GetFileName(path)}");
            RevealExport?.Invoke(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = string.Format(Strings.Activity_ExportFailed, LogSanitizer.SanitizePath(ex.Message));
            StatusFailed = true;
            AppLog.Log($"diagnostics: export failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Shows the written file in Explorer. The app sets it; tests leave it null.</summary>
    public Action<string>? RevealExport { get; set; }
}
