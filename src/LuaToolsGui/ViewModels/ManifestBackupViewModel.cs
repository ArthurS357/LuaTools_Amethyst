using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using Microsoft.Win32;

namespace LuaToolsGui.ViewModels;

/// <summary>A selectable backup mode. <see cref="Mode"/> is persisted; <see cref="Display"/> is localised.</summary>
public sealed record ManifestBackupModeOption(string Display, ManifestBackupMode Mode);

/// <summary>Settings → Manifest backup: mode, destination folder and the "back up existing games" batch.</summary>
public sealed partial class ManifestBackupViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ManifestBackupService _backups;

    public ManifestBackupModeOption[] ModeOptions { get; } =
    [
        new(Resources.Strings.Settings_ManifestBackup_Mode_Off, ManifestBackupMode.Disabled),
        new(Resources.Strings.Settings_ManifestBackup_Mode_Folder, ManifestBackupMode.LocalFolder),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOn))]
    [NotifyCanExecuteChangedFor(nameof(BackupAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportIndexCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFolderCommand))]
    private ManifestBackupModeOption _selectedMode;

    /// <summary>Drives the folder row and the batch button: shown only while the feature is on.</summary>
    public bool IsOn => SelectedMode.Mode != ManifestBackupMode.Disabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackupAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportIndexCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFolderCommand))]
    private string _folder;

    /// <summary>Why the picked folder was refused, or null.</summary>
    [ObservableProperty] private string? _folderError;

    /// <summary>Progress while the batch runs, then its summary. Null = hidden.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStatusBar))]
    private string? _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRunning))]
    [NotifyPropertyChangedFor(nameof(ShowStatusBar))]
    [NotifyCanExecuteChangedFor(nameof(BrowseCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackupAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportIndexCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(GenerateMissingCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelRunCommand))]
    private bool _isRunning;

    /// <summary>Installed games with no backup, from the last "Verify integrity" (empty until then).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissing))]
    [NotifyCanExecuteChangedFor(nameof(GenerateMissingCommand))]
    private IReadOnlyList<long> _missing = [];

    public bool HasMissing => Missing.Count > 0;

    /// <summary>The read-only custom source folder ("" = none).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCustomSourceCommand))]
    private string _customSource;

    /// <summary>Why the picked custom source was refused, or null.</summary>
    [ObservableProperty] private string? _customSourceError;

    public bool IsNotRunning => !IsRunning;

    /// <summary>Drives the discrete status banner: shown while running or when a status message is present.</summary>
    public bool ShowStatusBar => IsRunning || Status is not null;

    public ManifestBackupViewModel(SettingsService settings, ManifestBackupService backups)
    {
        _settings = settings;
        _backups = backups;
        _selectedMode = ModeOptions.First(o => o.Mode == settings.ManifestBackupMode); // field init: no write-back
        _folder = settings.ManifestBackupFolder ?? "";
        _customSource = settings.CustomSourceDirectory ?? "";
    }

    partial void OnSelectedModeChanged(ManifestBackupModeOption value)
    {
        _settings.ManifestBackupMode = value.Mode;
        if (value.Mode == ManifestBackupMode.Disabled) FolderError = null;
        _backups.InvalidateCatalog();
    }

    /// <summary>A mode card's click (Settings → Backup &amp; Maintenance): same path as the old ComboBox selection.</summary>
    [RelayCommand]
    private void SelectMode(ManifestBackupModeOption? option)
    {
        if (option is not null && !IsRunning) SelectedMode = option;
    }

    /// <summary>"Open" beside the vault or the custom source: Explorer on that folder, read-only. Checked on
    /// click, never in CanExecute (an offline synced drive must not stall the UI thread for a button state).</summary>
    [RelayCommand(CanExecute = nameof(HasPath))]
    private void OpenPath(string? path)
    {
        // Fully qualified only: the shell resolves a relative path against System32 (ShellOpenStartInfo), not
        // against the directory Exists checked. A missing folder (unplugged drive) opens nothing.
        if (string.IsNullOrEmpty(path) || !System.IO.Path.IsPathFullyQualified(path) || !System.IO.Directory.Exists(path))
            return;
        try
        {
            System.Diagnostics.Process.Start(SteamService.ShellOpenStartInfo(path))?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Log($"Settings: open folder failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool HasPath(string? path) => !string.IsNullOrEmpty(path);

    private bool CanBrowse() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private void Browse()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Resources.Strings.Settings_ManifestBackup_ChooseFolder,
            InitialDirectory = System.IO.Directory.Exists(Folder) ? Folder : "",
        };
        if (dialog.ShowDialog() == true) TrySetFolder(dialog.FolderName);
    }

    /// <summary>Persist <paramref name="path"/> when the policy accepts it; otherwise keep the old folder and say why.</summary>
    public bool TrySetFolder(string path)
    {
        if (!_backups.IsAcceptableFolder(path)
            || (_settings.CustomSourceDirectory is { } src && ManifestPackageExchange.Overlaps(path, src)))
        {
            FolderError = Resources.Strings.Settings_ManifestBackup_FolderRefused;
            return false;
        }

        FolderError = null;
        _settings.ManifestBackupFolder = path;
        Folder = path;
        _backups.InvalidateCatalog();
        return true;
    }

    // Path-only (IsConfigured, no disk access): CanExecute runs on the UI thread, and an offline drive must not
    // stall it. The run itself re-checks the folder on disk. Batch and verify exclude each other via IsRunning.
    private bool CanRun() => IsOn && !IsRunning && _backups.IsConfigured;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task BackupAllAsync(CancellationToken ct) => RunAsync("batch", async progress =>
    {
        var summary = await _backups.BackupAllAsync(progress, ct);
        return summary is null ? Resources.Strings.Err_SteamNotFound : Describe(summary);
    }, Resources.Strings.Settings_ManifestBackup_Running);

    /// <summary>Settings → "Verify integrity": the read-only vault check, in the background, cancellable.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task VerifyAsync(CancellationToken ct) => RunAsync("verify", async progress =>
    {
        var report = await _backups.VerifyVaultAsync(progress, ct);
        if (report is null) return Resources.Strings.Settings_ManifestBackup_FolderRefused;
        // Coverage rides along: installed games against the vault's catalog (metadata only, no extra hydration).
        var coverage = await _backups.GetCoverageAsync(ct);
        Missing = coverage?.Missing ?? [];
        return coverage is null ? Describe(report) : Describe(report) + " " + Describe(coverage);
    }, Resources.Strings.Settings_ManifestBackup_Verifying);

    /// <summary>
    /// Stop whichever run is active. The toolkit owns each command's token source (created per execution,
    /// never disposed under us), so this only signals it: the batch stops between games and its finally still
    /// re-syncs index.json; verify stops between games too. The buttons come back when the run returns.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void CancelRun()
    {
        BackupAllCommand.Cancel();
        VerifyCommand.Cancel();
        ExportIndexCommand.Cancel();
        ImportFolderCommand.Cancel();
        GenerateMissingCommand.Cancel();
    }

    /// <summary>"Export index": the verified manifest-index.json other PCs read as a custom source.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ExportIndexAsync(CancellationToken ct) => RunAsync("export", async _ =>
    {
        var export = await _backups.ExportIndexAsync(ct);
        return export is null ? Resources.Strings.Settings_ManifestBackup_FolderRefused : string.Format(
            CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_ExportIndexDone, export.Exported, export.Refused);
    }, Resources.Strings.Settings_ManifestBackup_Running);

    /// <summary>"Import folder…": pick a folder of packages, then <see cref="ImportFromAsync"/>.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ImportFolderAsync(CancellationToken ct)
    {
        var dialog = new OpenFolderDialog { Title = Resources.Strings.Settings_ManifestBackup_ImportFolder };
        return dialog.ShowDialog() == true ? ImportFromAsync(dialog.FolderName, ct) : Task.CompletedTask;
    }

    /// <summary>Import <paramref name="folder"/> into the vault and report the four totals inline.</summary>
    internal Task ImportFromAsync(string folder, CancellationToken ct)
    {
        if (ManifestPackageExchange.Overlaps(folder, Folder))
        {
            Status = Resources.Strings.Settings_ManifestBackup_ImportRefusedFolder;
            return Task.CompletedTask;
        }
        return RunAsync("import", async progress =>
        {
            var s = await _backups.ImportFolderAsync(folder, progress, ct);
            return s is null ? Resources.Strings.Settings_ManifestBackup_FolderRefused : Describe(s);
        }, Resources.Strings.Settings_ManifestBackup_Running);
    }

    private bool CanGenerate() => CanRun() && HasMissing;

    /// <summary>Package every installed game the last check found without a backup.</summary>
    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private Task GenerateMissingAsync(CancellationToken ct) => RunAsync("generate", async progress =>
    {
        var (generated, failed) = await _backups.GenerateMissingAsync(Missing, progress, ct);
        var coverage = await _backups.GetCoverageAsync(ct);
        Missing = coverage?.Missing ?? [];
        return string.Format(CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_GenerateResult,
            generated, failed);
    }, Resources.Strings.Settings_ManifestBackup_Running);

    [RelayCommand]
    private void BrowseCustomSource()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Resources.Strings.Settings_CustomSource_Title,
            InitialDirectory = System.IO.Directory.Exists(CustomSource) ? CustomSource : "",
        };
        if (dialog.ShowDialog() == true) TrySetCustomSource(dialog.FolderName);
    }

    /// <summary>Persist <paramref name="path"/> as the custom source when acceptable; otherwise keep the old one.</summary>
    public bool TrySetCustomSource(string path)
    {
        if (!_backups.IsAcceptableCustomSource(path))
        {
            CustomSourceError = Resources.Strings.Settings_CustomSource_Refused;
            return false;
        }
        CustomSourceError = null;
        _settings.CustomSourceDirectory = path;
        CustomSource = path;
        _backups.InvalidateCatalog();
        return true;
    }

    private bool HasCustomSource() => !string.IsNullOrEmpty(CustomSource);

    [RelayCommand(CanExecute = nameof(HasCustomSource))]
    private void ClearCustomSource()
    {
        CustomSourceError = null;
        _settings.CustomSourceDirectory = null;
        CustomSource = "";
        _backups.InvalidateCatalog();
    }

    /// <summary>Shared run shell: IsRunning, progress text that a late callback cannot overwrite, and the outcome.</summary>
    private async Task RunAsync(string what, Func<IProgress<(int Done, int Total)>, Task<string>> run, string progressFormat)
    {
        IsRunning = true;
        bool active = true;
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (!active) return;
            Status = string.Format(CultureInfo.CurrentCulture, progressFormat, p.Done, p.Total);
        });
        try
        {
            string result = await run(progress);
            active = false;
            Status = result;
        }
        catch (OperationCanceledException)
        {
            active = false;
            Status = Resources.Strings.Settings_ManifestBackup_Cancelled; // stopped on request: not an error
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            active = false;
            AppLog.Log($"Settings: manifest backup {what} failed: {ex.GetType().Name}: {ex.Message}");
            Status = ex.Message;
        }
        finally
        {
            active = false;
            IsRunning = false;
        }
    }

    internal static string Describe(ManifestVaultReport r)
    {
        string text = string.Format(
            CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_VerifyResult,
            r.Count(ManifestVaultHealth.Healthy), r.Count(ManifestVaultHealth.LuaOnly),
            r.Count(ManifestVaultHealth.Corrupt), r.Count(ManifestVaultHealth.Unreadable));
        return r.NeedsAttention.Count == 0 ? text : text + " " + string.Format(
            CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_VerifyAttention,
            string.Join(", ", r.NeedsAttention.Select(static id => id.ToString(CultureInfo.InvariantCulture))));
    }

    internal static string Describe(ManifestCoverage c) => string.Format(
        CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_Coverage, c.Missing.Count, c.Installed);

    internal static string Describe(ManifestImportSummary s) => string.Format(
        CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_ImportResult,
        s.Imported, s.Promoted, s.Existing, s.Refused);

    internal static string Describe(ManifestBackupSummary s) => string.Format(
        CultureInfo.CurrentCulture, Resources.Strings.Settings_ManifestBackup_Result,
        s.Count(ManifestBackupChange.New), s.Count(ManifestBackupChange.Updated),
        s.Count(ManifestBackupChange.Unchanged), s.Failed, s.WithoutManifests.Count);
}
