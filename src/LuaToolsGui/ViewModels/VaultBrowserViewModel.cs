using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;

namespace LuaToolsGui.ViewModels;

/// <summary>Filter boxes of the Vault tab, in on-screen order.</summary>
public enum VaultFilter
{
    All,
    Archived,
    Complete,
    LuaOnly,
}

/// <summary>One package of the offline manifest vault, as its index.json / metadata.json describe it.</summary>
public sealed partial class VaultRowViewModel(VaultBrowserViewModel parent, ManifestBackupIndexEntry entry, string name, bool installed)
    : ObservableObject
{
    public ManifestBackupIndexEntry Entry { get; } = entry;
    public long AppId => Entry.AppId;
    public string Name { get; } = name;

    /// <summary>In the vault but no longer in stplug-in: the copy is the only one left.</summary>
    public bool IsArchived { get; } = !installed;

    public bool IsComplete => Entry.HasManifests;

    public string KindLabel => IsComplete
        ? string.Format(CultureInfo.CurrentCulture, Resources.Strings.Vault_Kind_Complete, Entry.ManifestCount)
        : Resources.Strings.Add_Local_Kind_LuaOnly;

    public string StateLabel => IsArchived ? Resources.Strings.Vault_State_Archived : Resources.Strings.Vault_State_Installed;

    public string UpdatedLabel => string.Format(CultureInfo.CurrentCulture, Resources.Strings.Vault_Updated,
        Entry.UpdatedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    public string AppIdText => AppId.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReinstallCommand))]
    private bool _isInstalling;

    private bool CanReinstall() => !IsInstalling;

    [RelayCommand(CanExecute = nameof(CanReinstall))]
    private Task ReinstallAsync() => parent.ReinstallAsync(this);
}

/// <summary>
/// The Games hub's fourth tab: every package of the offline manifest vault, games no longer installed included.
/// Reads the vault through <see cref="ManifestBackupService.GetIndex"/> (index.json, or a metadata scan when it is
/// missing), never the zips; a reinstall goes through <see cref="ManifestBackupService.RestoreAsync"/>, the same
/// verified gate the Add page and the HTTP bridge use, so Home and Manage refresh on <see cref="LuaInstaller.Installed"/>.
/// </summary>
public sealed partial class VaultBrowserViewModel : ObservableObject
{
    private readonly ManifestBackupService? _backups;
    private readonly LuaInstaller? _installer;
    private readonly SteamAppListCache? _appList;
    private List<VaultRowViewModel> _all = [];
    private int _loadVersion;

    /// <summary>All optional so view tests can stand the tab up without a vault; no service reads as "not configured".</summary>
    public VaultBrowserViewModel(ManifestBackupService? backups = null, LuaInstaller? installer = null,
        SteamAppListCache? appList = null)
    {
        _backups = backups;
        _installer = installer;
        _appList = appList;
    }

    /// <summary>Set by App: the shared dark confirmation (Cancel is the default).</summary>
    public Func<ConfirmRequest, bool>? Confirm { get; set; }

    public ObservableCollection<VaultRowViewModel> Rows { get; } = [];

    [ObservableProperty] private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFilter))]
    [NotifyPropertyChangedFor(nameof(IsArchivedFilter))]
    [NotifyPropertyChangedFor(nameof(IsCompleteFilter))]
    [NotifyPropertyChangedFor(nameof(IsLuaOnlyFilter))]
    private VaultFilter _filter = VaultFilter.All;

    public bool IsAllFilter { get => Filter == VaultFilter.All; set { if (value) Filter = VaultFilter.All; } }
    public bool IsArchivedFilter { get => Filter == VaultFilter.Archived; set { if (value) Filter = VaultFilter.Archived; } }
    public bool IsCompleteFilter { get => Filter == VaultFilter.Complete; set { if (value) Filter = VaultFilter.Complete; } }
    public bool IsLuaOnlyFilter { get => Filter == VaultFilter.LuaOnly; set { if (value) Filter = VaultFilter.LuaOnly; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotConfigured))]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches))]
    [NotifyPropertyChangedFor(nameof(ShowList))]
    private bool _isConfigured;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotConfigured))]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches))]
    [NotifyPropertyChangedFor(nameof(ShowList))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches))]
    [NotifyPropertyChangedFor(nameof(ShowList))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int _totalCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches))]
    [NotifyPropertyChangedFor(nameof(ShowList))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int _visibleCount;

    [ObservableProperty] private int _archivedCount;

    /// <summary>Result of the last reinstall, read out by screen readers.</summary>
    [ObservableProperty] private string? _status;
    [ObservableProperty] private bool _statusFailed;

    public bool ShowNotConfigured => !IsLoading && !IsConfigured;
    public bool ShowEmpty => !IsLoading && IsConfigured && TotalCount == 0;
    public bool ShowNoMatches => !IsLoading && IsConfigured && TotalCount > 0 && VisibleCount == 0;
    public bool ShowList => IsConfigured && VisibleCount > 0;

    public string SummaryText => string.Format(CultureInfo.CurrentCulture, Resources.Strings.Vault_Summary,
        VisibleCount, TotalCount, ArchivedCount);

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnFilterChanged(VaultFilter value) => ApplyFilter();
    partial void OnArchivedCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));

    /// <summary>Re-read the vault index and stplug-in off the UI thread. A newer call wins over an older one.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        int version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var (enabled, index, installed) = await Task.Run(() =>
            {
                var (on, idx) = _backups?.GetIndex() ?? (false, null);
                return (on, idx, on ? _installer?.InstalledAppIds() ?? [] : []);
            });
            if (version != _loadVersion) return;

            IsConfigured = enabled;
            _all = index is null ? [] : [.. index.Games
                .Select(g => new VaultRowViewModel(this, g, DisplayName(g), installed.Contains(g.AppId)))
                .OrderBy(static r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
            TotalCount = _all.Count;
            ArchivedCount = _all.Count(static r => r.IsArchived);
            ApplyFilter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"vault browser: index unreadable: {ex.GetType().Name}");
            if (version == _loadVersion) { _all = []; TotalCount = 0; ArchivedCount = 0; ApplyFilter(); }
        }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
        }
    }

    private string DisplayName(ManifestBackupIndexEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name!
        : _appList?.GetName(entry.AppId) is { Length: > 0 } listed ? listed
        : entry.AppId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Pure filter rule shared by the view and its tests: a name or appid substring, then the box.</summary>
    internal static bool Matches(string name, long appId, bool archived, bool complete, string query, VaultFilter filter)
    {
        bool box = filter switch
        {
            VaultFilter.Archived => archived,
            VaultFilter.Complete => complete,
            VaultFilter.LuaOnly => !complete,
            _ => true,
        };
        if (!box) return false;
        string q = query.Trim();
        return q.Length == 0
            || name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || appId.ToString(CultureInfo.InvariantCulture).Contains(q, StringComparison.Ordinal);
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var row in _all.Where(r => Matches(r.Name, r.AppId, r.IsArchived, r.IsComplete, SearchText, Filter)))
            Rows.Add(row);
        VisibleCount = Rows.Count;
    }

    /// <summary>
    /// One-click reinstall from the vault. A game whose lua is still installed asks first (the vault copy replaces
    /// it); the restore itself is the fail-closed one (SHA-256 of the zip, entry screen) and refuses rather than
    /// installing anything it cannot verify.
    /// </summary>
    internal async Task ReinstallAsync(VaultRowViewModel row)
    {
        if (_backups is null || row.IsInstalling) return;
        if (_installer?.ReadInstalledLua(row.AppId) is not null
            && Confirm?.Invoke(new ConfirmRequest(
                Resources.Strings.Vault_Overwrite_Title,
                string.Format(CultureInfo.CurrentCulture, Resources.Strings.Vault_Overwrite_Body, row.Name),
                Resources.Strings.Vault_Reinstall,
                IsDanger: false,
                Heading: row.Name)) != true)
            return;

        row.IsInstalling = true;
        Status = null;
        StatusFailed = false;
        bool succeeded = false;
        try
        {
            var result = await _backups.RestoreAsync(row.AppId);
            succeeded = result.Ok;
            StatusFailed = !result.Ok;
            Status = string.Format(CultureInfo.CurrentCulture,
                result.Ok ? Resources.Strings.Add_Local_Installed : Resources.Strings.Add_Local_Failed, row.Name);
            AppLog.Log(result.Ok
                ? $"vault browser: reinstalled {row.AppId} from the vault ({result.ManifestCount} manifest(s))"
                : $"vault browser: reinstall of {row.AppId} refused: {result.Failure}");
        }
        catch (OperationCanceledException) { /* app shutting down */ }
        finally { row.IsInstalling = false; }

        if (succeeded) await LoadAsync(); // the game is no longer archived
    }
}
