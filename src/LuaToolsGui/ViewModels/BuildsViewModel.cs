using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>Instant local filter pills for the full-width Depots grid (zero network calls).</summary>
public enum BuildsQuickFilter
{
    All,
    WithStoredBuilds,
    WithoutActiveLua,
}

/// <summary>
/// One depot/DLC row in the Builds page's breakdown. Title = name or "Depot"; Meta = id · size · os ·
/// lang. ManifestId is this lua's ACTIVE pin, CommentedManifestId a pin that exists but was commented
/// out by "Auto Update Apps", and PublicManifestId what Steam currently ships.
/// </summary>
public record DepotRow(
    long Id, string Title, string Meta, bool IsDlc, bool IsShared, string SteamDbUrl,
    string? ManifestId, string? CommentedManifestId, string? PublicManifestId,
    bool IsInLua = false, bool IsEnabled = false, bool CanToggle = false, bool IsBaseApp = false)
{
    /// <summary>Locked = this lua pins the depot to a fixed manifest (an ACTIVE setManifestid).</summary>
    public bool IsLocked => ManifestId is not null;

    /// <summary>
    /// The lock switch needs a setManifestid line to comment in/out. Without one there's nothing to
    /// toggle — we'd have to invent a manifest id, which is not something to guess at.
    /// </summary>
    public bool CanLock => CanToggle && (ManifestId is not null || CommentedManifestId is not null);

    /// <summary>The enable switch is offered for anything the lua declares, except the base app — turning
    /// THAT off doesn't disable a depot, it breaks the whole file.</summary>
    public bool CanEnable => CanToggle && !IsBaseApp;

    /// <summary>
    /// The id whose lua lines the switches rewrite. Usually <see cref="Id"/>, but for a DLC the lua
    /// declares the DLC APP id rather than the depot id, and that's the line that has to change.
    /// </summary>
    public long ToggleId { get; init; }

    /// <summary>
    /// Free-text match for the depot search box: name, depot id, DLC app id, manifest ids, and the
    /// literal type words "DLC"/"SHARED". <see cref="Meta"/> already carries id · size · os · language,
    /// so searching it covers platform and size too; <see cref="ToggleId"/> is checked separately because
    /// a DLC's app id never appears in Meta.
    /// </summary>
    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string q = query.Trim();

        bool Has(string? s) => s is not null && s.Contains(q, StringComparison.OrdinalIgnoreCase);

        return Has(Title)
            || Has(Meta)
            || Has(Id.ToString())
            || Has(ToggleId.ToString())
            || Has(ManifestId)
            || Has(CommentedManifestId)
            || (IsDlc && Has("DLC"))
            || (IsShared && Has(Resources.Strings.Confirm_Shared));
    }

    /// <summary>The manifest line under the title, or null when this row has no pin at all.</summary>
    public string? ManifestLabel =>
        ManifestId is not null ? string.Format(Resources.Strings.Builds_Manifest, ManifestId)
        : CommentedManifestId is not null
            ? string.Format(Resources.Strings.Builds_Manifest, CommentedManifestId) +
              "  ·  " + Resources.Strings.Builds_PinDisabled
            : null;

    public bool HasManifest => ManifestLabel is not null;

    /// <summary>Greyed out when the pin exists but isn't in force (commented out).</summary>
    public bool IsPinActive => ManifestId is not null;

    /// <summary>Shown only when this lua is pinned to something OTHER than what Steam ships now —
    /// that's the whole point of picking an older build, so it's worth calling out.</summary>
    public string? OutdatedLabel =>
        ManifestId is not null && PublicManifestId is not null && ManifestId != PublicManifestId
            ? string.Format(Resources.Strings.Builds_ManifestLatest, PublicManifestId)
            : null;

    public bool IsOutdated => OutdatedLabel is not null;
}

/// <summary>
/// One row in the build switcher — always a stored <see cref="LuaVariant"/>. There is no "unsaved
/// changes" row any more: live bytes matching no saved build or preset ARE the Default, captured by
/// <see cref="LuaVault.SyncDefaultFromLive"/> before this list is built.
/// </summary>
public partial class VariantRowViewModel : ObservableObject
{
    public LuaVariant Variant { get; }

    public string Hash => Variant.Hash;
    public string? BuildId => Variant.BuildId;

    /// <summary>True when this row is what Steam is using right now — including when the live lua is
    /// this variant plus an unsaved edit (see <see cref="HasPendingEdit"/>).</summary>
    [ObservableProperty] private bool _isActive;

    /// <summary>
    /// True when the live lua is this variant with changes that haven't been saved back to it. Without
    /// surfacing this, a build mid-edit is indistinguishable from a saved one and switching away
    /// discards the work silently — the header's "Save to &lt;build&gt;" button being the only hint.
    /// </summary>
    public bool HasPendingEdit { get; init; }

    public string Label => Variant.DisplayLabel;

    public override string ToString() => Label; // what a screen reader says for the picker's value

    /// <summary>Sub-line: "8 depots · 3 DLC · Pinned" plus provenance and edit state when they apply.</summary>
    public string Meta
    {
        get
        {
            var parts = new List<string>
            {
                string.Format(Resources.Strings.Builds_Meta_Depots, Variant.DepotCount, Variant.DlcCount),
                Variant.IsPinned ? Resources.Strings.Builds_Pinned : Resources.Strings.Builds_AutoUpdating,
            };
            if (!string.IsNullOrWhiteSpace(Variant.Source))
                parts.Add(string.Format(Resources.Strings.Builds_Source, Variant.Source));
            if (HasPendingEdit) parts.Add(Resources.Strings.Builds_Meta_Unsaved);
            return string.Join("  ·  ", parts);
        }
    }

    public VariantRowViewModel(LuaVariant variant) => Variant = variant;
}

/// <summary>
/// Pick a game on the left, switch which stored lua is live on the right.
///
/// <para>
/// <b>Named "Depots" in the UI</b>, and its stored luas are "presets" there — the type names here
/// (Builds*, <see cref="LuaVariantKind.Build"/>, <c>Builds_*</c> resource keys) predate that and were
/// deliberately left alone: the codebase already has <see cref="SteamDepotInfo"/> and
/// <see cref="DepotRow"/> for actual Steam depots, so a DepotsViewModel beside them would be worse than
/// the mismatch. "Build" survives in the UI only where it means a real Steam build id (Build 7691388).
/// </para>
///
/// <para>
/// Steam only ever reads one file per game (stplug-in\&lt;appid&gt;.lua), so "which preset am I on" is
/// really "which of my stored luas is currently copied there". <see cref="LuaVault"/> answers that by
/// hashing the live file, which is why nothing here tracks an "active" flag of its own.
/// </para>
/// </summary>
public partial class BuildsViewModel : PagedListViewModel<LuaTileViewModel>
{
    private readonly SteamService _steam;
    private readonly LuaVault _vault;
    private readonly SteamAppListCache _appList;
    private readonly SteamAppInfoCache _appInfo;
    private readonly CoverCache _covers;
    private readonly SteamDepotInfo _depotInfo;
    private readonly DepotDownloaderService _depotTool;
    private readonly Services.Downloads.DownloadQueue _queue;
    private readonly Services.Downloads.ManifestJobFactory _jobs;
    private readonly ToastService _toast;
    private readonly SettingsService _settings;
    private readonly GameCleanupService _cleanup;
    private readonly LuaInstaller? _installer;
    private readonly SteamLibraryService _library;

    private List<LuaTileViewModel> _allGames = [];

    /// <summary>Guards against a slow depot fetch for a game the user has since navigated away from.</summary>
    private long _depotLoadToken;
    private long _installDirToken;

    public BuildsViewModel(SteamService steam, LuaVault vault, SteamAppListCache appList,
        SteamAppInfoCache appInfo, CoverCache covers, SteamDepotInfo depotInfo,
        DepotDownloaderService depotTool, ToastService toast,
        SettingsService settings,
        Services.Downloads.DownloadQueue queue, Services.Downloads.ManifestJobFactory jobs,
        GameCleanupService cleanup, SteamLibraryService? library = null, LuaInstaller? installer = null)
    {
        _cleanup = cleanup;
        _installer = installer;
        _library = library ?? new SteamLibraryService(steam);
        _queue = queue;
        _jobs = jobs;
        _depotTool = depotTool;
        _steam = steam;
        _vault = vault;
        _appList = appList;
        _appInfo = appInfo;
        _covers = covers;
        _depotInfo = depotInfo;
        _toast = toast;
        _settings = settings;

        // Full-width grid uses the same 12/24/48/All steps as Manage & Fixes. Legacy 10/17/25/50
        // sidebar defaults normalize to 24 in memory without writing to settings until changed.
        int savedSize = settings.BuildsPageSize;
        ViewMode = settings.DepotsViewMode;
        InitPageSize(savedSize is 0 or 12 or 24 or 48 ? savedSize : 24);

        // Any install (Add page, drag-drop, plugin) captures into the vault on a background thread —
        // refresh so a new build shows up without the user leaving the page.
        _vault.VaultChanged += appId => OnUi(() =>
        {
            if (ActiveGame?.AppId == appId) RefreshVariants();
        });
    }

    // Paging (Items/PageSize/CurrentPage/PageNumbers/PrevPage/NextPage/…), IsLoading, EmptyMessage and IsEmpty
    // are inherited from PagedListViewModel<LuaTileViewModel>.
    protected override void SavePageSizeSetting(int size) => _settings.BuildsPageSize = size;

    // ── Full-width Grid ↔ List ↔ Detail navigation + local filters ────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGridMode))]
    [NotifyPropertyChangedFor(nameof(IsListMode))]
    [NotifyPropertyChangedFor(nameof(GridItems))]
    [NotifyPropertyChangedFor(nameof(ListItems))]
    private LibraryViewMode _viewMode = LibraryViewMode.Grid;

    public bool IsGridMode => ViewMode == LibraryViewMode.Grid;
    public bool IsListMode => ViewMode == LibraryViewMode.List;
    public ObservableCollection<LuaTileViewModel>? GridItems => IsGridMode ? Items : null;
    public ObservableCollection<LuaTileViewModel>? ListItems => IsListMode ? Items : null;

    protected override void OnPageSliced(IReadOnlyList<LuaTileViewModel> slice)
    {
        OnPropertyChanged(nameof(GridItems));
        OnPropertyChanged(nameof(ListItems));
    }

    partial void OnViewModeChanged(LibraryViewMode value)
    {
        if (_settings.DepotsViewMode != value)
            _settings.DepotsViewMode = value;
    }

    public const string NameAscOption = ManageViewModel.NameAscOption;
    public const string NameDescOption = ManageViewModel.NameDescOption;
    public const string AppIdOption = ManageViewModel.AppIdOption;
    public const string RecentlyAddedOption = ManageViewModel.RecentlyAddedOption;

    public ObservableCollection<string> SortOptions { get; } =
        [NameAscOption, NameDescOption, AppIdOption, RecentlyAddedOption];

    [ObservableProperty] private string _selectedSort = NameAscOption;
    partial void OnSelectedSortChanged(string value) => ApplyGameFilter();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    [NotifyPropertyChangedFor(nameof(IsFilterActive))]
    [NotifyPropertyChangedFor(nameof(ShowFilterCount))]
    private string _searchText = "";
    partial void OnSearchTextChanged(string value) => ApplyGameFilter();

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    public int TotalCount => _allGames.Count;
    public bool IsFilterActive => !string.IsNullOrWhiteSpace(SearchText) || QuickFilter != BuildsQuickFilter.All;
    public bool ShowFilterCount => TotalCount > 0 && IsFilterActive;
    public string FilterCountText => $"{FilteredCount} / {TotalCount}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsFilterWithStoredBuilds))]
    [NotifyPropertyChangedFor(nameof(IsFilterWithoutActiveLua))]
    private BuildsQuickFilter _quickFilter = BuildsQuickFilter.All;

    partial void OnQuickFilterChanged(BuildsQuickFilter value) => ApplyGameFilter();

    public bool IsFilterAll => QuickFilter == BuildsQuickFilter.All;
    public bool IsFilterWithStoredBuilds => QuickFilter == BuildsQuickFilter.WithStoredBuilds;
    public bool IsFilterWithoutActiveLua => QuickFilter == BuildsQuickFilter.WithoutActiveLua;

    [RelayCommand]
    private void SetQuickFilter(BuildsQuickFilter filter) => QuickFilter = filter;

    /// <summary>Selected item when synchronized via deep-link or list selection.</summary>
    [ObservableProperty] private LuaTileViewModel? _selectedGame;

    /// <summary>
    /// The game currently open in the full-width Detail view, or null while showing the Grid.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(IsShowingDetail))]
    [NotifyPropertyChangedFor(nameof(IsShowingGrid))]
    // The depot-download and remove-files buttons are gated on HasSelection.
    [NotifyCanExecuteChangedFor(nameof(StartDepotDownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenRemoveFilesCommand))]
    private LuaTileViewModel? _activeGame;

    public bool HasSelection => ActiveGame is not null;
    public bool IsShowingDetail => HasSelection;
    public bool IsShowingGrid => !HasSelection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotRemoving))]
    [NotifyCanExecuteChangedFor(nameof(OpenRemoveFilesCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackToGridCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _isRemoving;

    public bool NotRemoving => !IsRemoving;

    /// <summary>Test seams so unit tests verify clipboard and Explorer calls without OS side effects.</summary>
    internal Action<string>? SetClipboardText { get; set; }
    internal Action<string>? OpenFolderAction { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuickActionFeedback))]
    private string? _quickActionFeedback;

    [ObservableProperty] private bool _quickActionFailed;

    public bool HasQuickActionFeedback => !string.IsNullOrEmpty(QuickActionFeedback);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenActiveGameFolder))]
    [NotifyCanExecuteChangedFor(nameof(OpenGameFolderCommand))]
    private string? _activeGameInstallDir;

    public bool CanOpenActiveGameFolder => ActiveGameInstallDir is not null;

    /// <summary>Set by App — opens the 3-scope removal dialog for the open game.</summary>
    public Func<long, string, Task<GameCleanupResult?>>? OpenCleanupDialog { get; set; }

    /// <summary>Set by App — dark "Remove game" confirmation (name, appid) → true to remove.</summary>
    public Func<string, long, bool>? ConfirmRemoveGame { get; set; }

    /// <summary>Set by App — dark confirmation for every other prompt. Unset = declined (fail-closed).</summary>
    public Func<ConfirmRequest, bool>? Confirm { get; set; }

    private bool Ask(ConfirmRequest request) => Confirm?.Invoke(request) == true;

    partial void OnSelectedGameChanged(LuaTileViewModel? value)
    {
        if (value is null) return; // a page change, not a deselection — keep showing the current game
        ActiveGame = value;
    }

    partial void OnActiveGameChanged(LuaTileViewModel? oldValue, LuaTileViewModel? newValue)
    {
        if (oldValue?.AppId != newValue?.AppId)
            Comparison.Close();
        CancelEdit();
        IsRenaming = false;
        IsDepotPickerOpen = false;
        DepotDownloadError = null;
        DepotDownloadDone = null;
        QuickActionFeedback = null;
        QuickActionFailed = false;
        ActiveGameInstallDir = null;
        // A filter carried over from the previous game would show the new one's table as empty or
        // half-missing, which reads as a data bug rather than a leftover search.
        DepotSearchText = "";
        RefreshVariants();
        _ = LoadDepotsAsync();
        _ = ResolveActiveGameInstallDirAsync(newValue);
    }

    private async Task ResolveActiveGameInstallDirAsync(LuaTileViewModel? game)
    {
        long token = Interlocked.Increment(ref _installDirToken);
        if (game is null)
        {
            ActiveGameInstallDir = null;
            return;
        }

        string? installDir = await Task.Run(() => _library.GetInstallDir(game.AppId));
        if (token != Interlocked.Read(ref _installDirToken) || !ReferenceEquals(ActiveGame, game))
            return;

        ActiveGameInstallDir = GameFolderPolicy.TryValidateGameFolder(installDir, out string validDir)
            ? validDir
            : null;
    }

    /// <summary>Open a game card in full-width Detail view.</summary>
    [RelayCommand]
    private void OpenGame(LuaTileViewModel? game)
    {
        if (game is null) return;
        ActiveGame = game;
        SelectedGame = game;
        ResolveGame(game);
    }

    /// <summary>Return from full-width Detail view back to the Depots grid.</summary>
    [RelayCommand(CanExecute = nameof(NotRemoving))]
    private void BackToGrid()
    {
        if (IsRemoving) return;
        Comparison.Close();
        IsDepotPickerOpen = false;
        DepotDownloadError = null;
        DepotDownloadDone = null;
        QuickActionFeedback = null;
        QuickActionFailed = false;
        ActiveGameInstallDir = null;
        CancelEdit();
        IsRenaming = false;
        ActiveGame = null;
        SelectedGame = null;
    }

    /// <summary>Open the 3-scope file-removal dialog for the currently open game.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenRemoveFiles))]
    private async Task OpenRemoveFilesAsync()
    {
        if (ActiveGame is not { } game || IsRemoving) return;
        if (OpenCleanupDialog is null) return;

        IsRemoving = true;
        try
        {
            var result = await OpenCleanupDialog(game.AppId, game.Name);
            if (result is null) return;
            await ApplyCleanupResultAsync(game, result);
        }
        finally
        {
            IsRemoving = false;
        }
    }

    private bool CanOpenRemoveFiles() => HasSelection && !IsRemoving;

    internal async Task ApplyCleanupResultAsync(LuaTileViewModel game, GameCleanupResult result)
    {
        if (result.IsBlocked)
        {
            _toast.Show(game.Name, GameCleanupMessages.Describe(game.Name, result), error: true);
            return;
        }

        _toast.Show(game.Name, GameCleanupMessages.Describe(game.Name, result), error: result.HasErrors);

        bool hasActiveLua = _vault.HasActiveLua(game.AppId);
        bool hasStoredBuilds = _vault.HasStoredBuilds(game.AppId);
        var variants = _vault.GetVariants(game.AppId);

        game.HasActiveLua = hasActiveLua;
        game.HasStoredBuilds = hasStoredBuilds;
        game.VariantCount = variants.Count;
        game.SavedBuildsOnly = variants.Count > 0 && !hasActiveLua;
        game.VariantBadge = BadgeFor(game.AppId);

        if (!hasActiveLua && !hasStoredBuilds)
        {
            _allGames = _allGames.Where(g => g.AppId != game.AppId).ToList();
            if (ActiveGame?.AppId == game.AppId)
            {
                ActiveGame = null;
                SelectedGame = null;
            }
            ApplyGameFilter(resetPage: false);
        }
        else
        {
            if (ActiveGame?.AppId == game.AppId)
            {
                if (result.GameFilesDeleted || result.AcfDeleted)
                    ActiveGameInstallDir = null;
                RefreshVariants();
                await LoadDepotsAsync(quiet: true);
            }
            ApplyGameFilter(resetPage: false);
        }

        if (result.AnyRemoved) await OfferRestartSteamAsync();
    }

    /// <summary>In-flight load, so concurrent callers JOIN it instead of racing past an empty list.</summary>
    private Task? _loading;

    /// <summary>
    /// Scan stplug-in and build the left-hand game list. Called when the page is shown.
    /// <para>
    /// Concurrent callers await the SAME load rather than the second one bailing out: navigating via
    /// "Manage Build" triggers the view's Loaded → LoadAsync AND SelectAppAsync → LoadAsync at once, and
    /// a bail-out there left SelectAppAsync looking at a still-empty list, so the deep-link silently
    /// reported the game as missing instead of selecting it.
    /// </para>
    /// </summary>
    public Task LoadAsync()
    {
        if (_loading is { IsCompleted: false }) return _loading;
        return _loading = LoadCoreAsync();
    }

    private async Task LoadCoreAsync()
    {
        IsLoading = true;
        try
        {
            string? dir = _steam.StPlugInDir;
            if (dir is null)
            {
                _allGames = [];
                EmptyMessage = Resources.Strings.Manage_Empty_NoSteam;
                ApplyGameFilter();
                return;
            }

            await _appList.EnsureLoadedAsync();

            var games = await Task.Run(() =>
            {
                // Three sources, because a game can be manageable here without Steam currently loading it:
                //   1. installed  — a live <appid>.lua Steam reads
                //   2. loose      — <appid>_<buildid>.lua sitting in stplug-in, inert until applied
                //   3. vaulted    — stored builds whose live lua has since been deleted
                var installed = Directory.Exists(dir)
                    ? LuaInstaller.EnumerateInstalled(dir).ToDictionary(f => f.AppId, f => f.Path)
                    : new Dictionary<long, string>();
                var appIds = new HashSet<long>(installed.Keys);
                foreach (var (appId, _, _) in _vault.EnumerateLooseBuildLuas()) appIds.Add(appId);
                foreach (long appId in _vault.AppsWithVariants()) appIds.Add(appId);

                return appIds
                    .Select(appId =>
                    {
                        string path = installed.TryGetValue(appId, out var p) ? p : Path.Combine(dir, $"{appId}.lua");
                        string? name = _appList.GetName(appId) ?? _appInfo.GetCached(appId)?.Name;
                        var added = File.Exists(path) ? File.GetLastWriteTime(path) : DateTime.MinValue;
                        return new LuaTileViewModel(appId, path, added,
                            name ?? string.Format(Resources.Strings.Common_AppFallback, appId), name is null);
                    })
                    .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });

            _allGames = games;
            EmptyMessage = Resources.Strings.Manage_Empty_NoLuas;
            ApplyGameFilter();
            await RefreshBadgesAsync();

            // Keep the current selection across a refresh; otherwise stay in Grid view.
            if (ActiveGame is { } prev)
            {
                ActiveGame = _allGames.FirstOrDefault(g => g.AppId == prev.AppId);
                SelectedGame = Items.FirstOrDefault(g => g.AppId == prev.AppId);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Pure local filtering across search text and quick filter pill.</summary>
    internal static List<LuaTileViewModel> FilterGames(
        IEnumerable<LuaTileViewModel> games, string searchText, BuildsQuickFilter filter)
    {
        string q = (searchText ?? string.Empty).Trim();
        bool hasQuery = !string.IsNullOrEmpty(q);
        var result = games is ICollection<LuaTileViewModel> col
            ? new List<LuaTileViewModel>(col.Count)
            : new List<LuaTileViewModel>();

        foreach (var g in games)
        {
            if (filter == BuildsQuickFilter.WithStoredBuilds && !g.HasStoredBuilds) continue;
            if (filter == BuildsQuickFilter.WithoutActiveLua && !g.SavedBuildsOnly && g.HasActiveLua) continue;
            if (hasQuery && !g.Matches(q)) continue;
            result.Add(g);
        }

        return result;
    }

    /// <summary>Pure deterministic sorting using only in-memory tile fields.</summary>
    internal static List<LuaTileViewModel> SortGames(IEnumerable<LuaTileViewModel> games, string sortOption) =>
        sortOption switch
        {
            NameDescOption => games.OrderByDescending(g => g.Name, StringComparer.OrdinalIgnoreCase)
                                   .ThenBy(g => g.AppId).ToList(),
            AppIdOption => games.OrderBy(g => g.AppId).ToList(),
            RecentlyAddedOption => games.OrderByDescending(g => g.AddedAt)
                                        .ThenBy(g => g.AppId).ToList(),
            _ => games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                      .ThenBy(g => g.AppId).ToList(), // NameAscOption (default)
        };

    /// <summary>Filtering only — badges are computed by <see cref="RefreshBadgesAsync"/>, not here. This
    /// runs on every search keystroke, and badging hashes files off disk. Search spans the WHOLE library,
    /// not just the visible page; the base re-slices and resets to page 1 unless <paramref name="resetPage"/> is false.</summary>
    private void ApplyGameFilter(bool resetPage = true)
    {
        var list = SortGames(FilterGames(_allGames, SearchText, QuickFilter), SelectedSort);
        if (_steam.StPlugInDir is not null)
        {
            EmptyMessage = _allGames.Count > 0
                ? Resources.Strings.Manage_Empty_NoMatch
                : Resources.Strings.Manage_Empty_NoLuas;
        }
        SetFiltered(list, resetPage);
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(IsFilterActive));
        OnPropertyChanged(nameof(ShowFilterCount));
        OnPropertyChanged(nameof(FilterCountText));
    }

    /// <summary>
    /// Confirm, then take a game off the Depots list for good.
    ///
    /// <para>
    /// The list is the union of three on-disk sources (see <see cref="LuaVault.ForgetGame"/>), so there was
    /// previously no way to undo an accidental add: deleting the live lua on the Manage page left the
    /// vaulted variants behind, and the game came straight back. This removes all three.
    /// </para>
    ///
    /// <para>
    /// Confirmed with a modal rather than an undoable toast because the operation deletes files and cannot
    /// be taken back — a dark modal (<see cref="ConfirmRemoveGame"/>) in the Manage cleanup dialog's chrome.
    /// </para>
    /// </summary>
    [RelayCommand]
    private void RemoveGame(LuaTileViewModel? tile)
    {
        // No confirm wired (tests that forget the seam) = no delete: the files are gone for good.
        if (tile is null || ConfirmRemoveGame?.Invoke(tile.Name, tile.AppId) != true) return;

        // Same guard as every cleanup, probed after the confirm (an operation may have started while the modal
        // was open): never delete a lua or vault folder a download, install or manifest backup is writing.
        if (_cleanup.IsAppBusy(tile.AppId))
        {
            _toast.Show(Resources.Strings.Builds_Title,
                GameCleanupMessages.DescribeBlock(tile.Name, GameCleanupBlockReason.OperationInProgress),
                error: true);
            return;
        }

        // Dropped BEFORE the delete. ForgetGame raises VaultChanged, whose handler re-runs RefreshVariants
        // for the active game — and that path calls SyncDefaultFromLive/AdoptLooseBuildLuas, which is the
        // very code that would recreate the vault we are in the middle of removing.
        if (ActiveGame?.AppId == tile.AppId)
        {
            ActiveGame = null;
            SelectedGame = null;
        }

        var result = _vault.ForgetGame(tile.AppId);

        // The live lua is the game's entry in Home and Manage: tell them it left, the same way the store-page
        // /remove does, instead of leaving the row up until the next manual refresh. A partial failure counts
        // when the live lua was already gone.
        if (LiveLuaDeleted(result)) _installer?.NotifyRemoved(tile.AppId);

        // The list is rebuilt for every outcome, including a failure: a partial purge still changed what
        // is on disk, and leaving the stale row up would misreport it.
        _allGames = _allGames.Where(g => g.AppId != tile.AppId).ToList();
        ApplyGameFilter();

        switch (result)
        {
            case GameRemoval.Failed f:
                // Re-scan rather than trusting the row we just dropped: on a partial failure the game may
                // legitimately still belong on the list.
                _ = ReloadAsync();
                _toast.Show(Resources.Strings.Builds_Title,
                    string.Format(Resources.Strings.Builds_RemoveGame_Failed, tile.Name, f.Reason),
                    error: true);
                break;

            case GameRemoval.NothingToRemove:
                // Its files were already gone; the row was stale. Dropping it is still the right outcome.
                _toast.Show(Resources.Strings.Builds_Title,
                    string.Format(Resources.Strings.Builds_RemoveGame_Gone, tile.Name));
                break;

            default:
                _toast.Show(Resources.Strings.Builds_Title,
                    string.Format(Resources.Strings.Builds_RemoveGame_Done, tile.Name));
                break;
        }
    }

    internal static bool LiveLuaDeleted(GameRemoval result) =>
        result is GameRemoval.Removed { Live: true } or GameRemoval.Failed { Partial.Live: true };

    /// <summary>Force a fresh scan of stplug-in, discarding any in-flight load.</summary>
    private Task ReloadAsync()
    {
        _loading = null;
        return LoadAsync();
    }

    /// <summary>Recompute every game's status badges and variant counts off the UI thread (purely local, zero HTTP).</summary>
    private async Task RefreshBadgesAsync()
    {
        var games = _allGames.ToList();
        var badges = await Task.Run(() =>
        {
            var looseApps = _vault.EnumerateLooseBuildLuas().Select(static b => b.AppId).ToHashSet();
            return games.ToDictionary(g => g.AppId, g =>
            {
                var variants = _vault.GetVariants(g.AppId);
                var (activeHash, hasActiveLua) = ProbeActiveLua(_vault, g.AppId, variants.Count);
                bool hasStoredBuilds = variants.Count > 0 || looseApps.Contains(g.AppId);
                bool savedOnly = variants.Count > 0 && !hasActiveLua;
                string? badge = activeHash is not null
                    ? variants.FirstOrDefault(v => v.Hash == activeHash)?.DisplayLabel
                    : null;
                return (Badge: badge, SavedOnly: savedOnly, HasStoredBuilds: hasStoredBuilds,
                    HasActiveLua: hasActiveLua, VariantCount: variants.Count);
            });
        });

        foreach (var g in games)
        {
            if (badges.TryGetValue(g.AppId, out var b))
            {
                g.VariantBadge = b.Badge;
                g.SavedBuildsOnly = b.SavedOnly;
                g.HasStoredBuilds = b.HasStoredBuilds;
                g.HasActiveLua = b.HasActiveLua;
                g.VariantCount = b.VariantCount;
            }
        }

        if (QuickFilter != BuildsQuickFilter.All)
            ApplyGameFilter(resetPage: false);
    }

    /// <summary>Stored builds but no live lua: the vault-only source of the list, which deleting the lua on
    /// the Manage page leaves behind.</summary>
    internal static bool HasSavedBuildsOnly(LuaVault vault, long appId) =>
        vault.HasVariants(appId) && !vault.HasActiveLua(appId);

    /// <summary>The live lua's hash is only worth computing when there is a stored variant to match it against;
    /// with none, existence is the whole answer and the file is never read.</summary>
    internal static (string? Hash, bool HasLive) ProbeActiveLua(LuaVault vault, long appId, int variantCount)
    {
        if (variantCount == 0) return (null, vault.HasActiveLua(appId));
        string? hash = vault.GetActiveHash(appId);
        return (hash, hash is not null);
    }

    /// <summary>
    /// The label shown next to a game in the list — what it's currently running. A game with nothing
    /// captured yet is untracked, not mislabelled, so it gets no badge; the same goes for a live hash the
    /// vault hasn't seen, which only happens before this game's first
    /// <see cref="LuaVault.SyncDefaultFromLive"/> and resolves to "Default" the moment it runs.
    /// </summary>
    private string? BadgeFor(long appId)
    {
        if (!_vault.HasVariants(appId)) return null;      // nothing captured for this game yet
        string? activeHash = _vault.GetActiveHash(appId);
        if (activeHash is null) return null;              // no live lua (a stored build that isn't applied)

        return _vault.GetVariants(appId).FirstOrDefault(v => v.Hash == activeHash)?.DisplayLabel;
    }

    /// <summary>Select a game by appid (the Manage flyout's "Manage Build" deep-link). Rescans if the
    /// list hasn't loaded yet or the game isn't in it.</summary>
    public async Task SelectAppAsync(long appId)
    {
        var game = _allGames.FirstOrDefault(g => g.AppId == appId);
        if (game is null)
        {
            await LoadAsync();
            game = _allGames.FirstOrDefault(g => g.AppId == appId);
        }
        if (game is null)
        {
            _toast.Show(Resources.Strings.Manage_Toast_NotFound_Title,
                Resources.Strings.Manage_Toast_NotFound_Body, error: true);
            return;
        }

        // Clear any search or quick filter so the game is definitely in the filtered set…
        if (!_filtered.Contains(game))
        {
            SearchText = "";
            QuickFilter = BuildsQuickFilter.All;
            ApplyGameFilter();
        }

        // …then jump to the PAGE holding it and enter full-width Detail view.
        int index = _filtered.IndexOf(game);
        if (index >= 0 && PageSize > 0) CurrentPage = index / PageSize + 1;

        ActiveGame = game;
        SelectedGame = Items.FirstOrDefault(g => g.AppId == appId);
        ResolveGame(game);
    }

    /// <summary>Called by the view as a game row scrolls into view — resolves its cover (cached after).</summary>
    public void ResolveGame(LuaTileViewModel game) => _ = game.EnsureResolvedAsync(_appInfo, _covers);

    /// <summary>Set by App — the reverse of Manage's "Manage Build": open this game on the Manage page.</summary>
    public Action<long>? NavigateToManage { get; set; }

    [RelayCommand]
    private void OpenInManage()
    {
        if (ActiveGame is { } game) NavigateToManage?.Invoke(game.AppId);
    }

    [RelayCommand]
    private void CopyAppId(LuaTileViewModel? tile = null)
    {
        tile ??= ActiveGame;
        if (tile is null) return;
        try
        {
            (SetClipboardText ?? Clipboard.SetText)(tile.AppIdText);
            QuickActionFailed = false;
            QuickActionFeedback = string.Format(CultureInfo.CurrentCulture, Resources.Strings.Common_AppIdCopied, tile.AppIdText);
        }
        catch (ExternalException)
        {
            QuickActionFailed = true;
            QuickActionFeedback = Resources.Strings.Downloads_Err_ClipboardBusy;
            if (!IsShowingDetail || !ReferenceEquals(tile, ActiveGame))
                _toast.Show(Resources.Strings.Manage_Action_CopyAppId, Resources.Strings.Downloads_Err_ClipboardBusy, error: true);
        }
    }

    [RelayCommand]
    private async Task OpenGameFolderAsync(LuaTileViewModel? tile = null)
    {
        tile ??= ActiveGame;
        if (tile is null) return;

        // The open game's folder was resolved off the UI thread when it opened; only a context-menu target
        // (another card) needs the libraryfolders.vdf + ACF reads, and those stay off the UI thread too.
        string? candidate = ReferenceEquals(tile, ActiveGame)
            ? ActiveGameInstallDir
            : await Task.Run(() => _library.GetInstallDir(tile.AppId));

        if (!GameFolderPolicy.TryValidateGameFolder(candidate, out string canonical))
        {
            if (ReferenceEquals(tile, ActiveGame)) ActiveGameInstallDir = null;
            QuickActionFailed = true;
            QuickActionFeedback = Resources.Strings.Game_FolderNotFound;
            if (!IsShowingDetail || !ReferenceEquals(tile, ActiveGame))
                _toast.Show(Resources.Strings.Manage_Action_OpenGameFolder, Resources.Strings.Game_FolderNotFound, error: true);
            return;
        }

        try
        {
            (OpenFolderAction ?? GameFolderPolicy.OpenInExplorer)(canonical);
            if (QuickActionFailed)
            {
                QuickActionFailed = false;
                QuickActionFeedback = null;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or ArgumentException)
        {
            QuickActionFailed = true;
            QuickActionFeedback = Resources.Strings.Game_FolderOpenFailed;
            if (!IsShowingDetail || !ReferenceEquals(tile, ActiveGame))
                _toast.Show(Resources.Strings.Manage_Action_OpenGameFolder, Resources.Strings.Game_FolderOpenFailed, error: true);
        }
    }

    protected override void OnIsLoadingStateChanged(bool isLoading) =>
        RefreshCommand.NotifyCanExecuteChanged();

    private bool CanRefresh() => !IsLoading && !IsLoadingDepots && NotRemoving;

    /// <summary>
    /// Reload the page. Drops the selected game's cached depot info first — that's a session-long memory
    /// cache, so without this Refresh rebuilt the list and re-read the vault but still showed the "latest
    /// build on Steam" figures fetched the first time the game was opened. Only the selected game's data
    /// is on screen, so there's nothing to gain from clearing the rest.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task Refresh()
    {
        if (ActiveGame is { } game) _depotInfo.Invalidate(game.AppId);
        return LoadAsync();
    }

    // ── Variants (right) ────────────────────────────────────────────

    public ObservableCollection<VariantRowViewModel> Variants { get; } = [];

    /// <summary>The row the user has highlighted. Selecting only STAGES a switch — Apply performs it, so
    /// a stray click can't silently swap which version of a game Steam downloads.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanRename))]
    [NotifyPropertyChangedFor(nameof(CanCompare))]
    private VariantRowViewModel? _selectedVariant;

    /// <summary>Set while a depot switch rebuilds the variant list, so the reselection it causes doesn't
    /// fire its own (spinner-showing) depot reload — the caller does one quiet reload instead.</summary>
    private bool _suppressDepotReload;

    partial void OnSelectedVariantChanged(VariantRowViewModel? value)
    {
        IsRenaming = false;
        // The table describes the SELECTED variant, so a user picking a different one must re-read it.
        if (!_suppressDepotReload) _ = LoadDepotsAsync();
    }

    /// <summary>
    /// True when the selected row IS the live lua — including when the live file is that preset plus
    /// unsaved changes (<see cref="ResolveActiveHash"/> keeps such a row active).
    ///
    /// <para>
    /// Deliberately ONE member rather than the same expression written at each use. The depot table and
    /// <see cref="EditLive"/> both have to answer "is the thing on screen the live file?", and when they
    /// disagreed the table described a preset's pre-edit bytes while edits went to the live file: a depot
    /// toggle wrote, the table reloaded from the stored copy, the switch sprang back, and the next click
    /// asked for the state it already thought it had — which <c>EditLive</c> then discarded as a no-op.
    /// Two clicks, one write, no error.
    /// </para>
    /// </summary>
    private bool SelectionDescribesLive => SelectedVariant is null or { IsActive: true };

    public bool CanApply => SelectedVariant is { IsActive: false };
    public bool CanDelete => SelectedVariant is { IsActive: false };
    public bool CanRename => SelectedVariant is not null;
    public bool CanCompare => SelectedVariant is { IsActive: false };

    /// <summary>1.11.0 comparator overlay (active lua vs a preset or the vault copy).</summary>
    public LuaCompareViewModel Comparison { get; } = new();

    /// <summary>The verified vault copy of a game's lua, or null. Set by the app when the manifest vault exists;
    /// <see cref="HasVaultCompare"/> hides the vault button otherwise.</summary>
    public Func<long, string?>? ReadVaultLua { get; set; }
    public bool HasVaultCompare => ReadVaultLua is not null;

    [RelayCommand]
    private void CompareSelected()
    {
        if (ActiveGame is not { } game || SelectedVariant is not { IsActive: false } variant) return;
        Comparison.Open(variant.Label, _vault.ReadLiveText(game.AppId), _vault.ReadText(game.AppId, variant.Hash), game.AppId);
    }

    [RelayCommand]
    private async Task CompareVaultAsync()
    {
        if (ActiveGame is not { } game || ReadVaultLua is not { } read) return;
        string? copy = await Task.Run(() => read(game.AppId));
        if (ActiveGame?.AppId != game.AppId) return;
        if (copy is null)
        {
            _toast.Show(game.Name, Resources.Strings.Compare_NoVaultCopy, error: true);
            return;
        }
        Comparison.Open(Resources.Strings.Compare_VaultLabel, _vault.ReadLiveText(game.AppId), copy, game.AppId);
    }

    [ObservableProperty] private string? _latestBuildLabel;

    /// <summary>
    /// Re-entrancy guard. The capture calls below raise <see cref="LuaVault.VaultChanged"/>, whose handler
    /// calls straight back into here — the inner pass would fill the list, then the outer pass would
    /// resume past its own Clear() and append everything a second time (every build listed twice).
    /// </summary>
    private bool _refreshingVariants;

    /// <summary>Rebuild the switcher from the vault + the live file's hash.</summary>
    private void RefreshVariants()
    {
        if (_refreshingVariants) return;
        _refreshingVariants = true;
        try { RefreshVariantsCore(); }
        finally { _refreshingVariants = false; }
    }

    private void RefreshVariantsCore()
    {
        Variants.Clear();
        SelectedVariant = null;

        if (ActiveGame is not { } game) return;

        // Point the single Default slot at the live lua before showing anything, so a lua that matches no
        // saved build — a fresh install, a hand edit, another tool — is listed as the Default rather than
        // going unrepresented.
        _vault.SyncDefaultFromLive(game.AppId);
        // Only auto-apply a loose <appid>_<buildid>.lua when one is newly discovered and adopted — never
        // resurrect a live lua after the user deliberately deleted it via Manage or Depots.
        if (_vault.AdoptLooseBuildLuasAndReport(game.AppId))
            _vault.ApplyBuildIfNothingLive(game.AppId);

        string? liveHash = _vault.GetActiveHash(game.AppId);
        var stored = _vault.GetVariants(game.AppId);

        // Mid-edit the live bytes match nothing stored — they're a divergence FROM a variant, and that
        // variant is what the user is looking at. Resolve it so the row stays active and selected.
        string? editBase = _vault.GetEditBase(game.AppId);
        string? activeHash = ResolveActiveHash(liveHash, stored, editBase);
        string? pendingHash = activeHash != liveHash ? activeHash : null;

        // Live matches a stored variant exactly, so nothing is pending — drop any edit base still on
        // record. Only Apply/SaveText/UpdateVariant clear it otherwise, so undoing an edit by hand (toggle
        // a depot off, then on) left the header offering "Save to <preset>" with nothing left to save.
        if (pendingHash is null && editBase is not null) _vault.SetEditBase(game.AppId, null);

        foreach (var v in stored)
            Variants.Add(new VariantRowViewModel(v)
            {
                IsActive = v.Hash == activeHash,
                HasPendingEdit = v.Hash == pendingHash,
            });

        SelectedVariant = Variants.FirstOrDefault(v => v.IsActive) ?? Variants.FirstOrDefault();

        string? badge = BadgeFor(game.AppId);
        bool savedOnly = HasSavedBuildsOnly(_vault, game.AppId);
        bool hasActiveLua = liveHash is not null;
        bool hasStoredBuilds = stored.Count > 0 || _vault.EnumerateLooseBuildLuas().Any(b => b.AppId == game.AppId);
        foreach (var g in _allGames.Where(g => g.AppId == game.AppId))
        {
            g.VariantBadge = badge;
            g.SavedBuildsOnly = savedOnly;
            g.HasActiveLua = hasActiveLua;
            g.HasStoredBuilds = hasStoredBuilds;
            g.VariantCount = stored.Count;
        }

        // Computed from the vault, so they only change when it does.
        OnPropertyChanged(nameof(EditBaseVariant));
        OnPropertyChanged(nameof(HasEditBase));
        OnPropertyChanged(nameof(SaveInPlaceLabel));
    }

    /// <summary>
    /// Which stored variant the switcher should treat as live.
    ///
    /// <para>
    /// Usually just "the one whose bytes match the live lua". The case worth naming is an edit in
    /// progress: writing to the live file makes it match NOTHING (the variant it came from still holds
    /// its pre-edit bytes under its old content hash), so the answer has to be the variant it diverged
    /// FROM — recorded as the edit base. Returning null there instead meant no row was active, the
    /// selection fell through to whatever sorted first (the Default, which
    /// <see cref="LuaVault.SyncDefaultFromLive"/> re-captures so it usually is), and the user was moved
    /// off the build they were editing mid-edit — taking the next depot toggle with them, into the
    /// Default's stored copy.
    /// </para>
    ///
    /// <para>Pure and static so it can be tested without the eight services the page needs.</para>
    /// </summary>
    internal static string? ResolveActiveHash(
        string? liveHash, IReadOnlyList<LuaVariant> stored, string? editBase)
    {
        if (liveHash is null) return null;                              // nothing installed
        if (stored.Any(v => v.Hash == liveHash)) return liveHash;       // ordinary case

        // Diverged. Fall back to the live hash when there's no usable base — no row matches, which is
        // the honest answer, and it must not throw. After a SyncDefaultFromLive this shouldn't arise.
        return editBase is not null && stored.Any(v => v.Hash == editBase) ? editBase : liveHash;
    }

    /// <summary>Set by App (1.11.0): the optional snapshot of saves + live lua taken before a preset is applied
    /// (<see cref="Services.Backups.ChangeSnapshot.TakeAsync"/>). False = the snapshot failed; the switch still runs.</summary>
    public Func<long, string, string, CancellationToken, Task<bool>>? TakeSnapshot { get; set; }

    /// <summary>Copy the selected variant over stplug-in\&lt;appid&gt;.lua, then offer a Steam restart.</summary>
    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (ActiveGame is not { } game || SelectedVariant?.Variant is not { } variant) return;

        if (TakeSnapshot is { } snapshot && !await snapshot(game.AppId, game.Name, "depots preset switch", CancellationToken.None))
            _toast.Show(game.Name, Resources.Strings.Snapshot_Failed, error: true);
        // The snapshot awaited: the selection may have moved meanwhile, and the switch is for what was clicked.
        if (!_vault.Apply(game.AppId, variant))
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Apply_Failed, error: true);
            return;
        }

        RefreshVariants();
        _toast.Show(Resources.Strings.Builds_Title,
            string.Format(Resources.Strings.Builds_Apply_Done, variant.DisplayLabel));
        _ = OfferRestartSteamAsync(); // never faults: RestartSteamAsync does not throw
    }

    [RelayCommand]
    private void DeleteVariant()
    {
        if (ActiveGame is not { } game || SelectedVariant?.Variant is not { } variant) return;

        if (!Ask(new ConfirmRequest(
                Resources.Strings.Builds_Delete_Title,
                string.Format(Resources.Strings.Builds_Delete_Body, variant.DisplayLabel),
                Resources.Strings.Builds_Action_Delete,
                Heading: game.Name)))
            return;

        if (_vault.Delete(game.AppId, variant.Hash)) RefreshVariants();
    }

    // ── Rename ──────────────────────────────────────────────────────

    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _renameText = "";

    [RelayCommand]
    private void StartRename()
    {
        if (SelectedVariant?.Variant is not { } v) return;
        RenameText = v.Label ?? v.DisplayLabel;
        IsRenaming = true;
    }

    /// <summary>Save the new name. Only sets the label — the build id and file are untouched, so a
    /// renamed build still knows which build it is.</summary>
    [RelayCommand]
    private void CommitRename()
    {
        if (ActiveGame is { } game && SelectedVariant?.Variant is { } v)
            _vault.Rename(game.AppId, v.Hash, RenameText);
        IsRenaming = false;
        RefreshVariants();
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    // ── Editor ──────────────────────────────────────────────────────

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _editorText = "";

    /// <summary>Edit the LIVE lua (what Steam actually reads), not the selected variant — editing a
    /// stored copy the user isn't running would be a confusing no-op.</summary>
    [RelayCommand]
    private void Edit()
    {
        if (ActiveGame is not { } game) return;
        EditorText = _vault.ReadLiveText(game.AppId);
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        EditorText = "";
    }

    /// <summary>Write the editor's text to stplug-in and store it — updating the build it came from
    /// when there is one, else letting the Default slot pick the new bytes up (see
    /// <see cref="SaveInPlace"/>).</summary>
    [RelayCommand]
    private void SaveEdit()
    {
        if (ActiveGame is not { } game) return;

        RememberEditBase(game.AppId);
        if (!_vault.WriteLive(game.AppId, EditorText))
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        IsEditing = false;
        SaveInPlace();
        _ = OfferRestartSteamAsync(); // never faults: RestartSteamAsync does not throw
    }

    /// <summary>
    /// Put the live lua back into the variant it was edited from, keeping that variant's name and build
    /// id. With no base — the edit started from the Default — there is nothing to save: the Default
    /// tracks the live lua, so syncing the slot IS the save. "Save as preset" stays available as its own
    /// button for when the user wants to keep a named copy.
    /// </summary>
    [RelayCommand]
    private void SaveInPlace()
    {
        if (ActiveGame is not { } game) return;

        string? baseHash = _vault.GetEditBase(game.AppId);
        if (baseHash is null) { _vault.SyncDefaultFromLive(game.AppId); return; }

        // Saving doesn't change a single byte of the live lua — it just gives it a home — so the depot
        // table is already correct. UpdateVariant raises VaultChanged, so suppress across it too.
        LuaVariant? updated;
        _suppressDepotReload = true;
        try
        {
            updated = _vault.UpdateVariant(game.AppId, baseHash, _vault.ReadLiveText(game.AppId));
            if (updated is not null)
            {
                RefreshVariants();
                SelectedVariant = Variants.FirstOrDefault(v => v.Hash == updated.Hash) ?? SelectedVariant;
            }
        }
        finally { _suppressDepotReload = false; }

        if (updated is null) { SaveAsPreset(); return; } // base vanished — don't lose the edit

        _ = LoadDepotsAsync(quiet: true);
        _toast.Show(Resources.Strings.Builds_Title,
            string.Format(Resources.Strings.Builds_Save_Updated, updated.DisplayLabel));
    }

    /// <summary>The variant Save would overwrite, for the button's label. Null → Save makes a new preset.</summary>
    public LuaVariant? EditBaseVariant =>
        ActiveGame is { } g && _vault.GetEditBase(g.AppId) is { } h
            ? _vault.GetVariants(g.AppId).FirstOrDefault(v => v.Hash == h)
            : null;

    public bool HasEditBase => EditBaseVariant is not null;

    /// <summary>e.g. Save to “Build 24410208” — names the target so an overwrite is never a surprise.</summary>
    public string SaveInPlaceLabel => EditBaseVariant is { } v
        ? string.Format(Resources.Strings.Builds_Action_SaveTo, v.DisplayLabel)
        : Resources.Strings.Builds_Action_SaveAsPreset;

    /// <summary>Store the edits as a named preset WITHOUT touching what Steam is running.</summary>
    [RelayCommand]
    private void SaveAsPreset()
    {
        if (ActiveGame is not { } game) return;

        string text = IsEditing ? EditorText : _vault.ReadLiveText(game.AppId);
        if (string.IsNullOrWhiteSpace(text)) return;

        var saved = _vault.SaveText(game.AppId, text, null);
        if (saved is null)
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        IsEditing = false;
        RefreshVariants();
        SelectedVariant = Variants.FirstOrDefault(v => v.Hash == saved.Hash) ?? SelectedVariant;
        _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Preset_Saved);
    }

    // ── Depot / DLC breakdown (moved here from the Manage flyout) ───

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _isLoadingDepots;
    [ObservableProperty] private string? _depotError;

    /// <summary>True while inspecting a build that ISN'T the one Steam is running. The switches still
    /// work — they edit that build in place — but the change lands differently (saved immediately, Steam
    /// unaffected until Apply), so it's worth saying so.</summary>
    [ObservableProperty] private bool _editingInactiveBuild;

    // Unfiltered rows as BuildRows produced them. The public lists below are the SEARCHED view of these
    // — filtering must never re-run BuildRows, which re-parses the lua and re-reads steamcmd.
    private IReadOnlyList<DepotRow> _allInLua = [];
    private IReadOnlyList<DepotRow> _allMissing = [];
    private IReadOnlyList<DepotRow> _allUnknown = [];

    [ObservableProperty] private IReadOnlyList<DepotRow> _inLua = [];
    [ObservableProperty] private IReadOnlyList<DepotRow> _missing = [];
    [ObservableProperty] private IReadOnlyList<DepotRow> _unknown = [];

    /// <summary>Free-text filter over all three depot sections at once.</summary>
    [ObservableProperty] private string _depotSearchText = "";

    partial void OnDepotSearchTextChanged(string value)
    {
        ApplyDepotFilter();
        OnPropertyChanged(nameof(HasNoDepotMatches));
    }

    /// <summary>True when a search is active and matched nothing anywhere — drives a "no matches" line so
    /// a filtered-to-empty table doesn't just look broken.</summary>
    public bool HasNoDepotMatches =>
        !string.IsNullOrWhiteSpace(DepotSearchText) && !IsLoadingDepots
        && InLua.Count == 0 && Missing.Count == 0 && Unknown.Count == 0;

    /// <summary>Re-slice the three sections from the unfiltered rows. Cheap: pure in-memory predicate.</summary>
    private void ApplyDepotFilter()
    {
        string q = DepotSearchText;
        InLua = _allInLua.Where(r => r.Matches(q)).ToList();
        Missing = _allMissing.Where(r => r.Matches(q)).ToList();
        Unknown = _allUnknown.Where(r => r.Matches(q)).ToList();
        OnPropertyChanged(nameof(HasNoDepotMatches));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InLuaToggleLabel))]
    private bool _isInLuaExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MissingToggleLabel))]
    private bool _isMissingExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownToggleLabel))]
    private bool _isUnknownExpanded;

    public int InLuaCount => InLua.Count;
    public int MissingCount => Missing.Count;
    public int UnknownCount => Unknown.Count;
    public bool HasInLua => InLua.Count > 0;
    public bool HasMissing => Missing.Count > 0;
    public bool HasUnknown => Unknown.Count > 0;
    public string InLuaToggleLabel => $"{(IsInLuaExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_InLua}";
    public string MissingToggleLabel => $"{(IsMissingExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_Missing}";
    public string UnknownToggleLabel => $"{(IsUnknownExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_Unknown}";

    partial void OnInLuaChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(InLuaCount)); OnPropertyChanged(nameof(HasInLua)); }
    partial void OnMissingChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(MissingCount)); OnPropertyChanged(nameof(HasMissing)); }
    partial void OnUnknownChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(UnknownCount)); OnPropertyChanged(nameof(HasUnknown)); }

    [RelayCommand] private void ToggleInLua() => IsInLuaExpanded = !IsInLuaExpanded;
    [RelayCommand] private void ToggleMissing() => IsMissingExpanded = !IsMissingExpanded;
    [RelayCommand] private void ToggleUnknown() => IsUnknownExpanded = !IsUnknownExpanded;

    /// <summary>Open a depot/DLC's SteamDB page (depot page for depots, app page for DLC).</summary>
    [RelayCommand]
    private static void OpenSteamDb(DepotRow row) => SteamService.OpenUrl(row.SteamDbUrl);

    /// <summary>Pin/unpin one depot — comments its setManifestid line in or out.</summary>
    [RelayCommand]
    private void ToggleLock(DepotRow row)
    {
        if (row.CanLock) EditLive(row, text => LuaEditor.SetDepotLocked(text, row.ToggleId, !row.IsLocked));
    }

    /// <summary>Switch one depot on/off — comments its addappid (decryption key) line in or out.</summary>
    [RelayCommand]
    private void ToggleEnabled(DepotRow row)
    {
        if (row.CanEnable) EditLive(row, text => LuaEditor.SetDepotEnabled(text, row.ToggleId, !row.IsEnabled));
    }

    /// <summary>
    /// Apply a text edit to whichever lua the depot table is currently showing.
    ///
    /// <para>
    /// Two routes, because there are two different things on screen:
    /// </para>
    /// <list type="bullet">
    /// <item><b>The live lua</b> (the row Steam is running) — write the file Steam reads. If that row is
    /// the Default, the edit lands in the Default slot immediately: <see cref="RememberEditBase"/> skips
    /// the Default, so no edit base is parked, and the <see cref="LuaVault.SyncDefaultFromLive"/> inside
    /// the refresh below adopts the new bytes. If it's a BUILD or preset, an edit base IS parked, the
    /// header's "Save to &lt;name&gt;" appears, and that row stays selected and badged ACTIVE with an
    /// "unsaved" marker — see <see cref="ResolveActiveHash"/>, which exists because the row silently
    /// losing its ACTIVE state here is what used to dump the user back on the Default mid-edit.</item>
    /// <item><b>A build that isn't applied</b> — write straight into that stored variant, keeping its
    /// name and build id. There's no live file to park a pending edit in (the live lua is a *different*
    /// variant), so this saves immediately; Steam is untouched until the user hits Apply.</item>
    /// </list>
    ///
    /// <para>
    /// Editing must never be routed to the live file while a non-live variant is displayed — the table
    /// on screen and the file being changed would be two different luas.
    /// </para>
    ///
    /// <para>
    /// <b>Two deliberate omissions, both reviewed — they look like oversights and aren't:</b>
    /// </para>
    /// <list type="bullet">
    /// <item><b>No Save step, and no undo, for a toggle on the Default.</b> The Default is the working
    /// copy, so flipping a switch rewrites the live lua and replaces the stored Default, discarding what
    /// was there. Keeping a state before experimenting is what "Save as preset" is for.</item>
    /// <item><b>No <c>OfferRestartSteam</c>.</b> <see cref="Apply"/> and <see cref="SaveEdit"/> both
    /// prompt; this must not, because a modal dialog on every switch flip would be unusable. The live lua
    /// changes right away but Steam won't read it until it restarts.</item>
    /// </list>
    /// </summary>
    private void EditLive(DepotRow row, Func<string, string> edit)
    {
        if (ActiveGame is not { } game) return;

        bool editingLive = SelectionDescribesLive;
        var target = SelectedVariant?.Variant;

        string before = editingLive || target is null
            ? _vault.ReadLiveText(game.AppId)
            : _vault.ReadText(game.AppId, target.Hash);
        if (string.IsNullOrEmpty(before)) return;

        string after = edit(before);
        if (after == before) return; // already in that state — don't churn the file or the UI

        // Suppress from BEFORE the write: both write paths raise VaultChanged, whose handler refreshes
        // the variants and reselects — which would fire its own spinner-showing reload before we got to
        // guard it. Only the redundant depot reloads are held off; one quiet pass runs at the end.
        bool ok;
        string? newHash = null;
        _suppressDepotReload = true;
        try
        {
            if (editingLive || target is null)
            {
                RememberEditBase(game.AppId);
                ok = _vault.WriteLive(game.AppId, after);
            }
            else
            {
                var updated = _vault.UpdateVariant(game.AppId, target.Hash, after);
                ok = updated is not null;
                newHash = updated?.Hash; // content-addressed: editing renames the stored file
            }
            if (ok) RefreshVariants();
        }
        finally { _suppressDepotReload = false; }

        if (!ok)
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        // Follow the edited variant to its new hash, or the switcher would snap back to the active build
        // and the user would watch their selection jump away mid-edit.
        if (newHash is not null)
            SelectedVariant = Variants.FirstOrDefault(v => v.Hash == newHash) ?? SelectedVariant;

        _ = LoadDepotsAsync(quiet: true);
    }

    /// <summary>
    /// Record which variant the live lua is about to diverge FROM, so Save can put the edit back where it
    /// came from. Must run BEFORE the write: afterwards the bytes match nothing and the origin is lost.
    /// A no-op once already diverged — the base is the variant the run of edits started at, not the last
    /// one touched.
    ///
    /// <para>
    /// The DEFAULT is deliberately never a base. It isn't a saved thing you write back to — it's the
    /// working copy, and it follows the live lua on its own (<see cref="LuaVault.SyncDefaultFromLive"/>).
    /// Setting it as a base would both offer a pointless "Save to Default" button and, worse, park an
    /// EditBaseHash that makes the sync skip its own slot.
    /// </para>
    /// </summary>
    private void RememberEditBase(long appId)
    {
        if (_vault.GetActiveVariant(appId) is { Kind: not LuaVariantKind.Default } current)
            _vault.SetEditBase(appId, current.Hash);
    }

    /// <summary>
    /// Compare the SELECTED variant's lua against the app's real depots + declared DLC. "In lua" =
    /// anything the lua adds (keyed depot OR keyless DLC entitlement). "Missing" = real depots/DLC the
    /// lua omits. "Unknown" = broken/0-byte/shared/unnamed noise.
    /// </summary>
    /// <param name="quiet">
    /// True when re-reading after a depot switch. The rows are already on screen and every input is
    /// cached in memory — blanking the table and showing "Loading depot info…" because a checkbox
    /// changed just makes the list flash. Leaves the current rows visible and swaps them at the end.
    /// </param>
    private async Task LoadDepotsAsync(bool quiet = false)
    {
        long token = ++_depotLoadToken;
        if (ActiveGame is not { } game)
        {
            // Clear the unfiltered rows too — leaving them would let a later filter pass resurrect the
            // previous game's depots.
            _allInLua = []; _allMissing = []; _allUnknown = [];
            InLua = []; Missing = []; Unknown = []; DepotError = null; IsLoadingDepots = false;
            return;
        }

        DepotError = null;
        if (!quiet)
        {
            IsLoadingDepots = true;
            _allInLua = []; _allMissing = []; _allUnknown = [];
            InLua = []; Missing = []; Unknown = [];
            LatestBuildLabel = null;
        }

        long appId = game.AppId;

        // Every variant is editable: the live one via the live lua, any other one in place. Only the
        // ROUTE differs (see EditLive), so this just drives the explanatory note.
        bool editingLive = SelectionDescribesLive;
        EditingInactiveBuild = !editingLive;

        // Read from wherever the edits GO. For a preset that isn't applied that's its stored copy — the
        // point of the switcher, inspecting one before committing to it. For the live row it must be the
        // live file: mid-edit the stored copy is the PRE-edit bytes, and describing those put the switches
        // back the way they were before the user touched them (see SelectionDescribesLive).
        string? storedHash = editingLive ? null : SelectedVariant!.Hash;

        var lua = await Task.Run(() => storedHash is not null
            ? ParseVariant(appId, storedHash)
            : _vault.LivePath(appId) is { } live ? LuaFileParser.Parse(live, appId) : null);

        if (token != _depotLoadToken) return; // user moved on

        var info = await _depotInfo.GetAsync(game.AppId);
        if (token != _depotLoadToken) return;

        if (info is null)
        {
            DepotError = Resources.Strings.Manage_DepotError;
            IsLoadingDepots = false;
            return;
        }

        if (info.PublicBuildId is not null)
            LatestBuildLabel = string.Format(Resources.Strings.Builds_LatestBuild, info.PublicBuildId);

        // BuildRows and the filter below call the synchronous GetCached; warm it off the UI thread first.
        await _appInfo.PreloadAsync(info.Depots.Where(d => d.DlcAppId is not null).Select(d => d.DlcAppId!.Value)
            .Concat(info.DlcIds));
        if (token != _depotLoadToken) return;

        BuildRows(info, lua);
        IsLoadingDepots = false;

        // Lazily resolve any DLC still showing "DLC <id>" via appdetails (throttled, persisted), then
        // rebuild rows. Covers both depot-backed DLC and store-only DLC from listofdlc.
        var named = Declarations(lua).Where(e => e.Value.Comment is not null).Select(e => e.Key).ToHashSet();
        var unnamedDlc = info.Depots.Where(d => d.DlcAppId is not null).Select(d => d.DlcAppId!.Value)
            .Concat(info.DlcIds).Distinct()
            .Where(a => _appList.GetName(a) is null && _appInfo.GetCached(a)?.Name is null && !named.Contains(a))
            .ToList();

        if (unnamedDlc.Count > 0)
        {
            await Parallel.ForEachAsync(unnamedDlc, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (id, _) => await _appInfo.ResolveAsync(id));
            if (token == _depotLoadToken) BuildRows(info, lua); // caches now populated
        }
    }

    /// <summary>
    /// Every id the lua declares, active or switched off, keyed by id. Disabled entries have to be
    /// included or a depot the user just switched off would drop out of "In lua" and take its switch
    /// with it — the row has to stay put so it can be switched back on.
    /// </summary>
    private static Dictionary<long, LuaEntry> Declarations(LuaContents? lua)
    {
        var all = new Dictionary<long, LuaEntry>();
        if (lua is null) return all;
        foreach (var e in lua.DisabledEntries) all[e.Id] = e;
        foreach (var e in lua.Entries) all[e.Id] = e;   // an active line wins over a commented one
        return all;
    }

    /// <summary>Parse a stored variant by copying it out to a temp file (LuaFileParser reads paths).</summary>
    private LuaContents? ParseVariant(long appId, string? hash)
    {
        if (hash is null) return null;
        string tmp = Path.Combine(Path.GetTempPath(), $"luabuilds_{Guid.NewGuid():N}.lua");
        try
        {
            File.WriteAllText(tmp, _vault.ReadText(appId, hash));
            return LuaFileParser.Parse(tmp, appId);
        }
        catch { return null; }
        finally { try { File.Delete(tmp); } catch { /* best effort */ } }
    }

    /// <summary>
    /// Split depots three ways: In-lua (declared), Missing (real depots the lua lacks), and Unknown
    /// (noise — unnamed DLC, 0-byte/broken depots, shared redists). DLC named from the caches.
    /// </summary>
    private void BuildRows(AppDepotInfo info, LuaContents? lua)
    {
        var declared = Declarations(lua);
        var active = lua?.Entries.Select(e => e.Id).ToHashSet() ?? [];
        long baseAppId = lua?.BaseAppId ?? info.AppId;
        var luaNames = declared.Where(kv => kv.Value.Comment is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Comment!);

        // Unified comparison set: every real depot + every declared DLC that has no depot of its own
        // (store-only entitlements). Without the latter, keyless entitlement DLC would vanish.
        var items = new List<ContentDepot>(info.Depots);
        var depotDlcIds = info.Depots.Where(d => d.DlcAppId is not null).Select(d => d.DlcAppId!.Value).ToHashSet();
        foreach (long dlcId in info.DlcIds)
            if (!depotDlcIds.Contains(dlcId))
                items.Add(new ContentDepot(dlcId, 0, dlcId, IsShared: false, Os: null, Language: null));

        bool DlcNameKnown(long dlcId) =>
            _appList.GetName(dlcId) is not null || _appInfo.GetCached(dlcId)?.Name is not null || luaNames.ContainsKey(dlcId);

        DepotRow Row(ContentDepot d)
        {
            // Prefer a real Steam name; fall back to the lua comment (e.g. "VC 2022 Redist").
            string? steamName = d.DlcAppId is { } dlcId ? (_appList.GetName(dlcId) ?? _appInfo.GetCached(dlcId)?.Name) : null;
            string title =
                steamName
                ?? luaNames.GetValueOrDefault(d.Id)
                ?? (d.IsDlc ? string.Format(Resources.Strings.Manage_DlcName, d.DlcAppId)
                    : d.IsShared ? Resources.Strings.Manage_SharedDepot : Resources.Strings.Manage_Depot);

            var meta = new List<string> { d.Id.ToString() };
            if (d.Size > 0) meta.Add(FormatSize(d.Size));
            if (!string.IsNullOrWhiteSpace(d.Os)) meta.Add(PrettyOs(d.Os));
            if (!string.IsNullOrWhiteSpace(d.Language)) meta.Add(d.Language!);

            string url = d.DlcAppId is { } dlc
                ? $"https://steamdb.info/app/{dlc}/"
                : $"https://steamdb.info/depot/{d.Id}/";

            // The switches act on the id the lua actually DECLARES. For a DLC that's the DLC app id, not
            // the depot id — toggling the depot id would rewrite a line that doesn't exist.
            long declId = declared.ContainsKey(d.Id) ? d.Id : d.DlcAppId ?? d.Id;
            declared.TryGetValue(declId, out var entry);
            bool inLua = entry is not null;

            return new DepotRow(d.Id, title, string.Join("  ·  ", meta), d.IsDlc, d.IsShared, url,
                entry?.ManifestId, entry?.CommentedManifestId, d.PublicManifestId,
                IsInLua: inLua,
                IsEnabled: active.Contains(declId),
                CanToggle: inLua,   // anything the lua declares can be switched, in any variant
                IsBaseApp: declId == baseAppId)
            { ToggleId = declId };
        }

        // In lua = the lua declares this id (a keyed depot OR a keyless DLC entitlement) or its DLC app
        // id — including declarations the user has switched off, so they can switch them back on.
        bool IsInLua(ContentDepot d) => declared.ContainsKey(d.Id) || (d.DlcAppId is { } a && declared.ContainsKey(a));

        // Unknown = noise to tuck away: shared redists, unnamed DLC, or 0-byte/broken depots.
        bool IsUnknown(ContentDepot d) =>
            d.IsShared
            || (d.IsDlc && !DlcNameKnown(d.DlcAppId!.Value))
            || (!d.IsDlc && d.Size == 0);

        _allInLua = items.Where(IsInLua).Select(Row).ToList();
        _allMissing = items.Where(d => !IsInLua(d) && !IsUnknown(d)).Select(Row).ToList();
        _allUnknown = items.Where(d => !IsInLua(d) && IsUnknown(d)).Select(Row).ToList();
        ApplyDepotFilter();
        RebuildDepotPicks(info, lua);
    }

    private static string PrettyOs(string os) => os switch
    {
        "windows" => "Windows",
        "macos" or "macosx" => "macOS",
        "linux" => "Linux",
        _ => os
    };

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        double gb = bytes / 1024d / 1024d / 1024d;
        if (gb >= 1) return $"{gb:0.##} GB";
        double mb = bytes / 1024d / 1024d;
        return $"{mb:0.#} MB";
    }

    private async Task OfferRestartSteamAsync()
    {
        if (Ask(RestartSteamRequest) && await _steam.RestartSteamAsync() == false)
            _toast.Show(Resources.Strings.Manage_RestartSteam_Title, Resources.Strings.Manage_RestartSteam_Failed, error: true);
    }

    /// <summary>Not destructive: a Primary (not Danger) confirm, still Cancel by default.</summary>
    internal static ConfirmRequest RestartSteamRequest => new(
        Resources.Strings.Manage_RestartSteam_Title,
        Resources.Strings.Manage_RestartSteam_Ask,
        Resources.Strings.Manage_RestartSteam_Title,
        IsDanger: false);

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }
}
