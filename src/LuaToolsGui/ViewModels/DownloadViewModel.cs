using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

public partial class SourceRowViewModel : ObservableObject
{
    private readonly DownloadViewModel _parent;

    public string Name { get; }
    public string DisplayName { get; }
    public string Status { get; }
    public string? DiscordUrl { get; }
    public bool NeedsKey { get; }

    /// <summary>"outdated" is a Hubcap manifest that exists but was rebuilt since ours was downloaded —
    /// still downloadable (that's the point of flagging it), just not "current".</summary>
    public bool IsAvailable => Status is "available" or "outdated";
    public string StatusLabel => Status.ToUpperInvariant();

    /// <summary>Hide the status badge when availability is unknown (e.g. a Hubcap row with no key set —
    /// we can't check, so we don't show a misleading badge; the "needs key" hint covers it instead).</summary>
    public bool ShowStatus => Status != "unknown";

    /// <summary>Hubcap key not configured — show a hint instead of a download button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private bool _isLocked;

    [ObservableProperty] private string? _statsText;
    [ObservableProperty] private bool _isSupporter;
    /// <summary>Greys the row out and swaps the download button for the "queued" notice. There is no
    /// fraction beside it any more - the bytes are reported on the Downloads page.</summary>
    [ObservableProperty] private bool _isDownloading;

    public bool CanDownload => IsAvailable && !IsLocked;

    public SourceRowViewModel(DownloadViewModel parent, string name, string status)
    {
        _parent = parent;
        Name = name;
        Status = status;
        var meta = SourceMeta.Get(name);
        DisplayName = meta.DisplayName ?? name;
        DiscordUrl = meta.DiscordUrl;
        NeedsKey = meta.RequiresUserKey;
    }

    [RelayCommand]
    private Task DownloadAsync() => _parent.DownloadFromSourceAsync(this);

    [RelayCommand]
    private void OpenDiscord()
    {
        if (DiscordUrl is not null)
            Process.Start(SteamService.ShellOpenStartInfo(DiscordUrl));
    }
}

/// <summary>One row in the overwrite-confirm diff (a depot/DLC the new lua adds or removes).</summary>
public record DiffRow(string Title, string Meta, bool IsDlc, bool IsShared, string SteamDbUrl);

/// <summary>A featured-game card on the Add page (Steam top-sellers / new-releases strips). Clicking it
/// loads that appid's details just like picking a search result.</summary>
public partial class FeaturedItem(long appId, string name, string? image) : GameTileItem(appId, name)
{
    public string? Image { get; } = image;
}

/// <summary>One search-autocomplete entry backed by <see cref="CoverCache"/> decoded bitmaps.</summary>
public partial class SearchResultItem(SteamSearchResult result) : GameTileItem(result.AppId, result.Name)
{
    public SteamSearchResult Result { get; } = result;
    public string? Icon => Result.Icon;
}

/// <summary>An offline package on the Add page (local backup or custom source), installable in one click.</summary>
public sealed partial class LocalPackageRowViewModel(DownloadViewModel parent, LocalPackageHit hit) : ObservableObject
{
    public LocalPackageHit Hit { get; } = hit;
    public long AppId => Hit.AppId;
    public string Name => Hit.Name;
    public bool LuaOnly => Hit.LuaOnly;

    /// <summary>Lua + manifests, as the package's own metadata says. A loose zip says nothing, so it is never
    /// labelled complete (<see cref="LocalPackageHit.KindKnown"/>).</summary>
    public bool IsComplete => Hit.KindKnown && !Hit.LuaOnly;

    public string? KindLabel => LuaOnly ? Resources.Strings.Add_Local_Kind_LuaOnly
        : IsComplete ? Resources.Strings.Add_Local_Kind_Complete
        : null;

    /// <summary>Thumbnail from the local cover cache only (<see cref="DownloadViewModel.ResolveLocalCoverAsync"/>).</summary>
    [ObservableProperty] private ImageSource? _coverImage;

    public string OriginLabel => Hit.Origin == LocalPackageOrigin.LocalBackup
        ? Resources.Strings.Add_Local_Badge_Backup
        : Resources.Strings.Add_Local_Badge_Custom;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool _isInstalling;

    private bool CanInstall() => !IsInstalling;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private Task InstallAsync() => parent.InstallLocalAsync(this);
}

public partial class DownloadViewModel : ObservableObject
{
    private readonly LuaToolsApiClient _api;
    private readonly HubcapService _hubcap;
    private readonly SettingsService _settings;
    private readonly AuthService _auth;
    private readonly ToastService _toast;
    private readonly LuaInstaller _installer;
    private readonly SteamAppListCache _appList;
    private readonly SteamAppInfoCache _appInfo;
    private readonly CoverCache _covers;
    private readonly SteamDepotInfo _depotInfo;
    private readonly HardwareAppIdService _hardware;
    private readonly CacheService _cache;
    private readonly DownloadQueue _queue;
    private readonly ManifestJobFactory _jobs;
    private readonly ManifestBackupService? _backups;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _localCts;
    private CancellationTokenSource? _detailsCts;

    /// <summary>Scopes the source-availability fetch (Hubcap status + stats + lua.tools CheckSources).
    /// Cancelled when a new fetch starts and whenever the selected app changes, so a slow check for the
    /// game the user just left can't finish late and repopulate the list behind the game they're on now.
    /// Downloads deliberately do NOT hang off this — an in-flight install must survive navigation.</summary>
    private CancellationTokenSource? _fetchCts;

    /// <summary>Abandon any in-flight source check. Called wherever <see cref="Details"/> is about to be
    /// replaced — the same places that already reset <see cref="_detailsCts"/>.</summary>
    private void CancelFetch()
    {
        _fetchCts?.Cancel();
        _fetchCts = null;
    }

    // Per-confirm steamcmd lookup: depot/DLC id → its real depot info (name/size/os/lang).
    private IReadOnlyDictionary<long, ContentDepot> _depotsById = new Dictionary<long, ContentDepot>();

    /// <summary>Set by App so a guest hitting "Download" can be sent through the Discord sign-in flow.</summary>
    public Func<Task>? RequestSignIn { get; set; }

    /// <summary>Set by App: navigate to Manage and open this appid's detail (the install banner's "Reveal").</summary>
    public Action<long>? NavigateToGame { get; set; }

    /// <summary>Set by App: bring this page up. The Downloads page's "Review" button on an item waiting on
    /// the overwrite overlay uses it — the overlay lives here, so that is where the user has to be.</summary>
    public Action? NavigateToAdd { get; set; }

    public ObservableCollection<SearchResultItem> SearchResults { get; } = [];

    /// <summary>Offline matches for the search text: the local backup vault and the custom source (no network).</summary>
    public ObservableCollection<LocalPackageRowViewModel> LocalResults { get; } = [];

    public bool HasLocalResults => LocalResults.Count > 0;

    /// <summary>Outcome of the last offline install, shown under the offline list (null = hidden).</summary>
    [ObservableProperty] private string? _localStatus;
    [ObservableProperty] private bool _localFailed;
    public ObservableCollection<SourceRowViewModel> Sources { get; } = [];
    public ObservableCollection<DlcDepot> DlcDepots { get; } = [];

    // ── Featured strips (Steam top-sellers / new-releases), shown when the page is idle ──
    public ObservableCollection<FeaturedItem> TopSellers { get; } = [];
    public ObservableCollection<FeaturedItem> NewReleases { get; } = [];

    // Per-row visibility so an empty category collapses (raised in LoadFeaturedAsync).
    public bool HasTopSellers => TopSellers.Count > 0;
    public bool HasNewReleases => NewReleases.Count > 0;

    /// <summary>Show the featured strips only when the user hasn't started anything — no text typed, no
    /// results open, no game loaded, no install banner. Once they search or pick a game, the strips hide.</summary>
    public bool ShowFeatured =>
        (TopSellers.Count > 0 || NewReleases.Count > 0)
        && string.IsNullOrWhiteSpace(SearchText)
        && !HasDetails && !HasSources && !HasInstallResult;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    [NotifyPropertyChangedFor(nameof(ShowImportPanel))]
    [NotifyPropertyChangedFor(nameof(SearchMode))]
    [NotifyPropertyChangedFor(nameof(HasSearchMode))]
    [NotifyPropertyChangedFor(nameof(SearchModeLabel))]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    private bool _isSearching;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowImportPanel))]
    private bool _isResultsOpen;

    /// <summary>Drives the search box's clear (×) button, like Manage, Depots and Fixes.</summary>
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    /// <summary>The "already have the files?" drop zone steps aside while a search shows results (online or
    /// offline) or a game is selected, so they get the whole card; it comes back as soon as the search is cleared,
    /// finds nothing (the empty state points at it), and whenever a drop/paste has a result line to show.</summary>
    public bool ShowImportPanel =>
        Drop.HasResult
        || (!HasDetails && (string.IsNullOrWhiteSpace(SearchText) || (!IsResultsOpen && !HasLocalResults)));

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    [NotifyPropertyChangedFor(nameof(ShowImportPanel))]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    private GameDetails? _details;

    [ObservableProperty] private ImageSource? _detailsCoverImage;

    partial void OnDetailsChanged(GameDetails? value)
    {
        DetailsCoverImage = null;
        DetailsOwnership = value is null ? LocalOwnership.None : OwnershipOf(value.AppId);
        if (value is not null)
            _ = ResolveDetailsCoverAsync(value);
    }

    public bool HasDetails => Details is not null;
    public string GenresText => Details is null ? "" : string.Join(", ", Details.Genres);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSources))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private bool _sourcesLoaded;

    public bool HasSources => SourcesLoaded && Sources.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDlcInfo))]
    [NotifyPropertyChangedFor(nameof(DlcComplete))]
    [NotifyPropertyChangedFor(nameof(CanGenerateDlc))]
    private DlcInfo? _dlcInfo;

    public bool HasDlcInfo => DlcInfo is not null;
    public bool DlcComplete => DlcInfo?.MissingCount == 0;
    // haveCount > 0 → keys exist; missingCount == 0 → addappid alone suffices (mirrors the website rule)
    public bool CanGenerateDlc => DlcInfo is not null && (DlcInfo.HaveCount > 0 || DlcInfo.MissingCount == 0);

    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty] private double _generateProgress;
    [ObservableProperty] private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastDownload))]
    private DownloadedFile? _lastDownload;

    public bool HasLastDownload => LastDownload is not null;

    /// <summary>Drag-and-drop installer shown on the Add page.</summary>
    public DropInstallViewModel Drop { get; }

    // Set while a luatools://install/silent/<id> install runs so the download path skips the interactive
    // overwrite-confirm overlay (there's no surfaced window for the user to confirm it on).
    private bool _silentInstall;

    /// <summary>
    /// Called by the protocol handler for luatools://install/&lt;appid&gt;. Seeds the app, fetches details,
    /// auto-picks the best source for THIS install only, and auto-fires the download. When
    /// <paramref name="onComplete"/> is supplied (the silent variant) the whole fetch→download→install chain
    /// runs headless and the final outcome is reported back via the callback (message, isError) so the caller
    /// can pop a tray notification.
    /// <para>
    /// It used to set <see cref="FastFetch"/>, which persists: one luatools:// link left FastFetch on for every
    /// later search. FastFetch is off by default and only the user's toggle turns it on.
    /// </para>
    /// </summary>
    public async Task ProtocolInstall(long appId, Action<string, bool>? onComplete = null)
    {
        _silentInstall = onComplete is not null;
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;
        ClearLocalResults();
        ResetResults();
        IsResultsOpen = false;

        try
        {
            Details = await _api.GetDetailsAsync(appId.ToString());
            OnPropertyChanged(nameof(GenresText));
        }
        catch (Exception ex)
        {
            AppLog.Log($"Download: loading app details failed (silent install): {ex.GetType().Name}: {ex.Message}");
            onComplete?.Invoke(Resources.Strings.Add_Err_Generic, true);
            _silentInstall = false;
            return;
        }

        if (HasDetails)
        {
            // Armed right before the fetch and consumed by its first line (all on the dispatcher), so a manual
            // Fetch during GetDetailsAsync or a second protocol install never sees another call's flag.
            _autoFetchOnce = true;
            await FetchCommand.ExecuteAsync(null);
        }

        // In FastFetch the chain (fetch → download → install) completes inline by the time we get here,
        // and the overwrite overlay is skipped in silent mode — so the outcome is fully settled. Report
        // InstallStatus on success/handled-failure, else whatever Error the chain left behind.
        if (onComplete is not null)
        {
            if (InstallStatus is not null)
                onComplete(InstallStatus, InstallFailed);
            else
                onComplete(Error ?? Resources.Strings.Add_Err_Generic, true);
            _silentInstall = false;
        }
    }

    /// <summary>One protocol install's auto-download, without touching the saved FastFetch setting.
    /// Set just before <see cref="FetchCommand"/> and cleared by the first line of <see cref="FetchAsync"/>.</summary>
    private bool _autoFetchOnce;

    // ── Steam-plugin headless add (reflected over HTTP; no window) ────
    /// <summary>Headless add driven by the Steam store plugin. Seeds the appid and runs the SAME
    /// FetchAsync pipeline the app UI uses (dynamic sources + Hubcap synth + key-gating + usage +
    /// FastFetch auto-download). The plugin polls state via the HTTP server and, when FastFetch is
    /// off, picks a source with <see cref="DownloadSourceByNameAsync"/>. Unlike ProtocolInstall this
    /// does NOT auto-download — it respects the user's FastFetch so the plugin popup matches the app.</summary>
    public async Task StartPluginAddAsync(long appId)
    {
        _silentInstall = true; // headless: no surfaced window to confirm an overwrite on
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;
        ClearLocalResults();
        ResetResults();
        IsResultsOpen = false;
        InstallStatus = null;
        Error = null;
        try
        {
            Details = await _api.GetDetailsAsync(appId.ToString());
            OnPropertyChanged(nameof(GenresText));
        }
        catch (Exception ex)
        {
            AppLog.Log($"Download: loading app details failed: {ex.GetType().Name}: {ex.Message}");
            Error = Resources.Strings.Add_Err_Generic;
            return;
        }
        if (HasDetails) await FetchCommand.ExecuteAsync(null);
    }

    /// <summary>Plugin picked a source by name (FastFetch-off path) — download+install it headlessly.</summary>
    public Task DownloadSourceByNameAsync(string name)
    {
        _silentInstall = true;
        var row = Sources.FirstOrDefault(s =>
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        return row is null ? Task.CompletedTask : DownloadFromSourceAsync(row);
    }


    // ── Install result banner ───────────────────────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstallResult))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private string? _installStatus;

    [ObservableProperty] private bool _installFailed;
    public bool HasInstallResult => InstallStatus is not null;

    // The appid the banner's "Reveal" opens. Captured at install time so it survives the user clearing
    // the search box (which nulls Details) while the banner is still showing.
    private long? _installedAppId;

    // ── Overwrite confirm overlay (base game whose lua already exists) ──
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffAdded))]
    private List<DiffRow> _diffAdded = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffRemoved))]
    private List<DiffRow> _diffRemoved = [];

    [ObservableProperty] private bool _isConfirmingOverwrite;
    [ObservableProperty] private string _confirmTitle = "";
    [ObservableProperty] private string? _confirmNoChanges;

    public bool HasDiffAdded => DiffAdded.Count > 0;
    public bool HasDiffRemoved => DiffRemoved.Count > 0;

    /// <summary>
    /// Settled by the confirm/cancel commands to release the queue's confirmation gate.
    /// </summary>
    /// <remarks>
    /// The download no longer runs inline, so "show the overlay and let a later command finish the
    /// install" cannot work — by then the queue is already awaiting an answer on a background item. The
    /// overlay now ANSWERS a pending gate instead of driving the install itself, which is also what makes
    /// the staged-file cleanup on a decline the queue's job rather than this page's.
    /// </remarks>
    private TaskCompletionSource<bool>? _pendingConfirm;

    private bool _suppressSearch;

    [ObservableProperty] private bool _fastFetch;
    partial void OnFastFetchChanged(bool value) => _settings.FastFetch = value;

    /// <summary>Re-sync the FastFetch toggle from the saved setting when the Add view appears — the Settings
    /// page exposes the same toggle, and both VMs are singletons that otherwise only read it at startup.</summary>
    public void SyncFastFetch() => FastFetch = _settings.FastFetch;

    public DownloadViewModel(LuaToolsApiClient api, HubcapService hubcap, SettingsService settings,
        AuthService auth, ToastService toast, LuaInstaller installer,
        SteamAppListCache appList, SteamAppInfoCache appInfo, CoverCache covers, SteamDepotInfo depotInfo,
        HardwareAppIdService hardware, DropInstallViewModel drop, CacheService cache,
        DownloadQueue queue, ManifestJobFactory jobs, ManifestBackupService? backups = null)
    {
        _backups = backups;
        _api = api;
        _hubcap = hubcap;
        _settings = settings;
        _auth = auth;
        _toast = toast;
        _installer = installer;
        _appList = appList;
        _appInfo = appInfo;
        _covers = covers;
        _depotInfo = depotInfo;
        _hardware = hardware;
        Drop = drop;
        // A paste (Ctrl+V) during a search reports in the drop zone: bring it back for the result line.
        Drop.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DropInstallViewModel.HasResult)) OnPropertyChanged(nameof(ShowImportPanel));
        };
        _cache = cache;
        _queue = queue;
        _jobs = jobs;
        _fastFetch = settings.FastFetch;
        // Singleton for the app's lifetime, like the installer: the subscription never needs undoing.
        _installer.Installed += OnLuaInstalled;
    }

    /// <summary>
    /// Pre-fill from the Manage page "Update" action and fetch the app's details directly. The appid
    /// is authoritative here, so resolve it straight away — don't route through search (bare numbers
    /// are now treated as title queries, not appids, so the text path would search instead of resolve).
    /// </summary>
    public void SeedSearch(long appId)
    {
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;

        ClearLocalResults();
        ResetResults();
        Details = null;
        IsResultsOpen = false;
        _ = FetchDetailsDebouncedAsync(appId.ToString());
    }

    /// <summary>Guests can browse but must sign in for gated actions. Returns true if a sign-in was triggered.</summary>
    private async Task<bool> PromptSignInIfGuestAsync(string message)
    {
        if (!_auth.IsGuest) return false;
        Error = message;
        _toast.Show(Resources.Strings.Fixes_SignInRequired, message);
        if (RequestSignIn is not null) await RequestSignIn();
        return true;
    }

    // ── Search ──────────────────────────────────────────────────────

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearch) return;

        // A new search retires the last drop/paste result, or it would keep the drop zone up under the results
        // for the rest of the session (ShowImportPanel). A paste made after typing still brings it back.
        if (!string.IsNullOrWhiteSpace(value)) Drop.ResultText = null;

        SearchSettled = false;
        ResetResults();
        Details = null;

        // Cleared the box → back to the idle/featured state: dismiss the leftover install banner
        // (ResetResults already cleared Error). Otherwise HasInstallResult keeps the featured strips hidden.
        if (string.IsNullOrWhiteSpace(value))
            InstallStatus = null;

        _ = SearchLocalAsync(value);

        string? appid = ExtractAppId(value);
        if (appid is not null)
        {
            IsResultsOpen = false;
            _ = FetchDetailsDebouncedAsync(appid);
            return;
        }

        _ = SearchDebouncedAsync(value);
    }

    private async Task SearchDebouncedAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = _searchCts = new CancellationTokenSource();
        var token = cts.Token;
        try
        {
            await Task.Delay(350, token);
            if (string.IsNullOrWhiteSpace(query) || query.Length > 100)
            {
                SearchResults.Clear();
                IsResultsOpen = false;
                return;
            }

            IsSearching = true;
            var results = await _api.SearchAsync(query.Trim(), token);
            if (token.IsCancellationRequested) return;

            SearchResults.Clear();
            foreach (var r in results)
                if (!_hardware.IsBlacklisted(r.AppId)) // hide Steam hardware
                    SearchResults.Add(new SearchResultItem(r) { Ownership = OwnershipOf(r.AppId) });
            IsResultsOpen = SearchResults.Count > 0;
            SearchSettled = true;
        }
        catch (OperationCanceledException) { /* superseded by newer input */ }
        catch (ApiException ex) { Error = ex.Message; }
        catch { /* network hiccup during typing — ignore */ }
        finally
        {
            if (_searchCts == cts) IsSearching = false;
        }
    }

    /// <summary>
    /// Offline search, beside (never instead of) the online one: it answers even when lua.tools / Hubcap are
    /// unreachable or no key is set. Reads only local metadata (index.json / manifest-index.json), off the UI thread.
    /// </summary>
    internal async Task SearchLocalAsync(string query, int debounceMs = 250)
    {
        _localCts?.Cancel();
        var cts = _localCts = new CancellationTokenSource();
        try
        {
            LocalStatus = null;
            LocalFailed = false;
            IReadOnlyList<LocalPackageHit> hits = [];
            if (_backups is { } backups && !string.IsNullOrWhiteSpace(query) && query.Length <= 100)
            {
                await Task.Delay(debounceMs, cts.Token);
                hits = await Task.Run(() => backups.SearchLocalPackages(query), cts.Token);
            }
            if (cts.Token.IsCancellationRequested) return;
            LocalResults.Clear();
            foreach (var h in hits) LocalResults.Add(new LocalPackageRowViewModel(this, h));
            NotifyLocalResultsChanged();
            // No token: cts is disposed below; a row cleared meanwhile is dropped by the relevance check instead.
            foreach (var row in LocalResults) _ = ResolveLocalCoverAsync(row);
        }
        catch (OperationCanceledException) { /* superseded by newer input */ }
        finally
        {
            if (ReferenceEquals(_localCts, cts)) _localCts = null;
            cts.Dispose();
        }
    }

    private void NotifyLocalResultsChanged()
    {
        OnPropertyChanged(nameof(HasLocalResults));
        OnPropertyChanged(nameof(ShowImportPanel));
        OnPropertyChanged(nameof(ShowNoResults));
    }

    private void ClearLocalResults()
    {
        _localCts?.Cancel();
        _localCts = null;
        LocalResults.Clear();
        NotifyLocalResultsChanged();
        LocalStatus = null;
        LocalFailed = false;
    }

    /// <summary>One-click offline install: verified (SHA-256 + screen) by the service before the installer runs.</summary>
    internal async Task InstallLocalAsync(LocalPackageRowViewModel row)
    {
        if (_backups is not { } backups || row.IsInstalling) return;
        row.IsInstalling = true;
        LocalStatus = null;
        try
        {
            var result = await backups.InstallLocalPackageAsync(row.Hit);
            LocalFailed = !result.Ok;
            LocalStatus = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                result.Ok ? Resources.Strings.Add_Local_Installed : Resources.Strings.Add_Local_Failed, row.Name);
            if (!result.Ok) AppLog.Log($"Download: offline install of {row.AppId} failed: {result.Failure}");
        }
        catch (OperationCanceledException) { /* app shutting down */ }
        finally { row.IsInstalling = false; }
    }

    private CancellationToken ReplaceDetailsToken()
    {
        _detailsCts?.Cancel();
        _detailsCts?.Dispose();
        _detailsCts = new CancellationTokenSource();
        return _detailsCts.Token;
    }

    private async Task FetchDetailsDebouncedAsync(string appid)
    {
        var token = ReplaceDetailsToken();
        CancelFetch(); // the source list belongs to the app being replaced
        try
        {
            await Task.Delay(400, token);
            Details = await _api.GetDetailsAsync(appid, token);
            OnPropertyChanged(nameof(GenresText));
        }
        catch (OperationCanceledException) { }
        catch { Details = null; }
    }

    [RelayCommand]
    private Task SelectResultAsync(SearchResultItem? result) =>
        result is null ? Task.CompletedTask : LoadSelectionAsync(result.AppId, result.Name);

    /// <summary>Click a featured-strip card → load that game's details (same path as a search result).</summary>
    [RelayCommand]
    private Task SelectFeaturedAsync(FeaturedItem? item) =>
        item is null ? Task.CompletedTask : LoadSelectionAsync(item.AppId, item.Name);

    private async Task LoadSelectionAsync(long appId, string name)
    {
        _suppressSearch = true;
        SearchText = name;
        _suppressSearch = false;

        IsResultsOpen = false;
        ClearLocalResults();
        ResetResults();

        var token = ReplaceDetailsToken();
        CancelFetch(); // the source list belongs to the app being replaced
        try
        {
            Details = await _api.GetDetailsAsync(appId.ToString(), token);
            OnPropertyChanged(nameof(GenresText));
        }
        catch (OperationCanceledException) { }
        catch { Details = null; }
    }

    // ── Cover art ────────────────────────────────────────────────────
    // Only the details card's header_image is the cover CoverCache stores (covers\<appid>.jpg, shared with
    // Manage, Home and Fixes). Search icons and featured capsules are different art: they reuse a header that
    // is already cached, and otherwise show their own URL in memory. They are never written into the shared
    // cache, and no failure here marks an appid missing; that stays CoverCache's call, made only when Steam
    // definitively has no cover (see ManageViewModel.ResolveCoverFileAsync).

    public void ResolveSearchCover(SearchResultItem? item) => _ = ResolveSearchCoverAsync(item);

    internal Task ResolveSearchCoverAsync(SearchResultItem? item, CancellationToken ct = default)
    {
        if (item is null || item.CoverImage is not null || item.CoverRequested) return Task.CompletedTask;
        item.CoverRequested = true;
        return ResolveCoverAsync(
            item.AppId,
            item.Icon,
            persistRemote: false,
            () => item.CoverImage is null && SearchResults.Contains(item),
            img => item.CoverImage = img,
            ct);
    }

    public void ResolveFeaturedCover(FeaturedItem? item) => _ = ResolveFeaturedCoverAsync(item);

    internal Task ResolveFeaturedCoverAsync(FeaturedItem? item, CancellationToken ct = default)
    {
        if (item is null || item.CoverImage is not null || item.CoverRequested) return Task.CompletedTask;
        item.CoverRequested = true;
        return ResolveCoverAsync(
            item.AppId,
            item.Image,
            persistRemote: false,
            () => item.CoverImage is null,
            img => item.CoverImage = img,
            ct);
    }

    internal Task ResolveDetailsCoverAsync(GameDetails? details, CancellationToken ct = default) =>
        details is null || details.AppId <= 0
            ? Task.CompletedTask
            : ResolveCoverAsync(
                details.AppId,
                details.HeaderImage,
                persistRemote: true,
                () => Details?.AppId == details.AppId,
                img => DetailsCoverImage = img,
                ct);

    /// <summary>
    /// Decoded cache, then the cached file, then (only when <paramref name="persistRemote"/>, i.e. the URL IS
    /// the header) a CoverCache download, which already dedupes per appid. The relevance check and the
    /// assignment run together ON the UI thread, which owns <see cref="SearchResults"/> and
    /// <see cref="Details"/>, so a late result for a cleared row, or for game A after the user moved on to B,
    /// is dropped there.
    /// </summary>
    private async Task ResolveCoverAsync(
        long appId,
        string? remoteUrl,
        bool persistRemote,
        Func<bool> stillRelevant,
        Action<ImageSource> assign,
        CancellationToken ct)
    {
        try
        {
            ImageSource? img = appId > 0 ? _covers.TryGetDecoded(appId) : null;
            if (img is null && appId > 0)
            {
                string? local = await Task.Run(() => _covers.GetLocalPath(appId), ct).ConfigureAwait(false);
                if (local is null && persistRemote && !string.IsNullOrWhiteSpace(remoteUrl) && !_covers.IsKnownMissing(appId))
                    local = await _covers.EnsureAsync(appId, remoteUrl).ConfigureAwait(false);
                if (local is not null)
                    img = await Task.Run(() => _covers.GetOrDecode(appId, local), ct).ConfigureAwait(false);
            }

            // Display-only fallback for every kind of art, the details header included when EnsureAsync was
            // skipped (known missing) or failed: memory only, never covers\<appid>.jpg, never MarkMissing.
            if (img is null && !string.IsNullOrWhiteSpace(remoteUrl))
                img = await _covers.GetOrFetchTransientAsync(remoteUrl, ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            await OnUiAsync(() =>
            {
                if (stillRelevant() && img is { } art)
                    assign(art);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* caller aborted, or the dispatcher is shutting down */ }
    }

    private static Task OnUiAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return dispatcher.InvokeAsync(action).Task;
    }

    /// <summary>Fetch the Steam featured strips once (top sellers + new releases). Best-effort: on failure
    /// the collections stay empty and the strips simply don't render. Steam hardware (Deck, Index, …) is
    /// filtered out via the hardware blacklist.</summary>
    public async Task LoadFeaturedAsync()
    {
        if (TopSellers.Count > 0 || NewReleases.Count > 0) return; // already loaded
        await _hardware.EnsureFreshAsync(); // make sure the blacklist is current before filtering
        var (top, fresh) = await _api.GetFeaturedAsync();
        foreach (var i in top)
            if (!_hardware.IsBlacklisted(i.Id)) TopSellers.Add(new FeaturedItem(i.Id, i.Name, i.LargeCapsuleImage));
        foreach (var i in fresh)
            if (!_hardware.IsBlacklisted(i.Id)) NewReleases.Add(new FeaturedItem(i.Id, i.Name, i.LargeCapsuleImage));
        OnPropertyChanged(nameof(HasTopSellers));
        OnPropertyChanged(nameof(HasNewReleases));
        OnPropertyChanged(nameof(ShowFeatured));
        NotifySpotlightChanged();
        await RefreshOwnershipAsync();
    }

    [RelayCommand]
    private void CloseResults() => IsResultsOpen = false;

    // ── Fetch (sources or DLC info, depending on app type) ─────────

    private bool CanFetch() => HasDetails && !IsChecking;

    [RelayCommand(CanExecute = nameof(CanFetch))]
    private async Task FetchAsync()
    {
        bool autoDownload = FastFetch || _autoFetchOnce;
        _autoFetchOnce = false;
        if (Details is null) return;
        // DLC info is login-only; manifest source checking is public (guests allowed).
        if (Details.IsDlc && await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Dlc)) return;
        ResetResults();
        IsChecking = true;
        _fetchCts?.Cancel();
        var cts = _fetchCts = new CancellationTokenSource();
        var ct = cts.Token;
        try
        {
            if (Details.IsDlc)
            {
                if (Details.BaseAppId is null)
                {
                    Error = Resources.Strings.Add_Err_BaseGame;
                    return;
                }
                DlcInfo = await _api.GetDlcInfoAsync(Details.AppId.ToString(), Details.BaseAppId);
                DlcDepots.Clear();
                // Included depots first, then missing — mirrors the website ordering
                foreach (var d in DlcInfo?.Depots.OrderByDescending(d => d.Included) ?? Enumerable.Empty<DlcDepot>())
                    DlcDepots.Add(d);
            }
            else
            {
                var statuses = await _api.CheckSourcesAsync(Details.AppId.ToString());

                // The manifest backend no longer reports the Hubcap/Morrenus source — synthesize it
                // ourselves from a direct Hubcap status check (or show it locked if no key is set).
                await AddHubcapSourceAsync(statuses, Details.AppId.ToString(), ct);

                // Premium (key-gated) sources first, like the website
                foreach (var (name, status) in statuses.OrderByDescending(kv => SourceMeta.Get(kv.Key).RequiresUserKey ? 1 : 0))
                    Sources.Add(new SourceRowViewModel(this, name, status));

                await ApplyHubcapStateAsync(ct);

                if (autoDownload)
                {
                    var best = Sources.FirstOrDefault(s => s.CanDownload);
                    if (best is null)
                    {
                        Error = Resources.Strings.Add_FastFetch_NoSource;
                        return;
                    }
                    await DownloadFromSourceAsync(best, ct);
                }
                else
                {
                    SourcesLoaded = true;
                    await RefreshStandardUsageAsync();
                }
            }
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer fetch, or the user moved to another app. Not a failure — leave the
            // error line alone so a stale check can't paint a message over the current selection.
        }
        catch (Exception ex)
        {
            AppLog.Log($"Download: source check failed: {ex.GetType().Name}: {ex.Message}");
            Error = Resources.Strings.Add_Err_Generic;
        }
        finally
        {
            // Only the CURRENT fetch owns these flags. A superseded one landing late here would clear
            // IsChecking while the live fetch is still running, re-enabling the button mid-check.
            if (ReferenceEquals(_fetchCts, cts))
            {
                IsChecking = false;
                _fetchCts = null;
            }
            cts.Dispose();
        }
    }

    /// <summary>The Hubcap source name as the website/source-meta keys it.</summary>
    private const string HubcapSourceName = "Sadie (Morrenus)";

    /// <summary>
    /// Inject the Hubcap row into the source-status map. The manifest backend no longer returns it, so
    /// availability comes from a direct Hubcap status check using the user's own key. With no key we still
    /// surface the row (as "available") so it shows up locked with the "needs a key" hint.
    /// </summary>
    private async Task AddHubcapSourceAsync(Dictionary<string, string> statuses, string appid, CancellationToken ct)
    {
        string? key = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(key))
        {
            // No key → we genuinely can't check (the status endpoint needs the key). Mark it "unknown"
            // so the row shows up locked with the "needs a key" hint and NO misleading availability badge.
            statuses[HubcapSourceName] = "unknown";
            return;
        }

        var status = await _hubcap.CheckStatusAsync(key, appid, ct);
        statuses[HubcapSourceName] = status switch
        {
            HubcapResult<HubcapManifestStatus>.Ok { Value.ManifestFileExists: true } ok when
                ManifestFreshnessPolicy.IsStale(_cache.GetInstalledManifestFileModified(appid), ok.Value) => "outdated",
            HubcapResult<HubcapManifestStatus>.Ok { Value.ManifestFileExists: true } => "available",
            HubcapResult<HubcapManifestStatus>.Ok or HubcapResult<HubcapManifestStatus>.NotFound => "unavailable",
            // Hubcap didn't answer, or answered with a fault. "unavailable" would be a claim we can't
            // support — it reads as "this game isn't on Hubcap", which is a different thing entirely.
            _ => "unknown",
        };
    }

    private async Task ApplyHubcapStateAsync(CancellationToken ct = default)
    {
        var keyRows = Sources.Where(s => s.NeedsKey).ToList();
        if (keyRows.Count == 0) return;

        // No key configured → lock the premium rows (the row shows the "needs Hubcap key" hint).
        string? key = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(key))
        {
            foreach (var row in keyRows) row.IsLocked = true;
            return;
        }

        var result = await _hubcap.GetStatsAsync(key, ct);
        foreach (var row in keyRows)
        {
            // Lock only on a definite "no". A dropped connection used to lock the premium rows exactly as
            // if the quota were spent, so a momentary network blip looked like a used-up key — and the
            // user had no way to tell, or to retry past it. Now an unreachable Hubcap leaves the row
            // enabled and the download itself reports what actually went wrong.
            row.IsLocked = result switch
            {
                HubcapResult<HubcapStats>.Ok ok => !ok.Value.CanMakeRequests,
                HubcapResult<HubcapStats>.Unauthorized or HubcapResult<HubcapStats>.RateLimited => true,
                _ => false,
            };
            if (result is HubcapResult<HubcapStats>.Ok s)
                row.StatsText = $"{s.Value.DailyUsage}/{s.Value.DailyLimit}";
        }
    }

    /// <summary>
    /// Refresh the standard "X/25" daily usage badge on every non-Hubcap source row (those count
    /// toward the lua.tools daily limit; Hubcap sources show their own X/25 instead — that figure comes
    /// from the key's own daily_limit, which the live API reports as 25, not the 800 this once claimed).
    /// Signed-in only.
    /// </summary>
    public async Task RefreshStandardUsageAsync()
    {
        var standardRows = Sources.Where(s => !s.NeedsKey).ToList();
        if (standardRows.Count == 0) return;
        if (_auth.IsGuest) return;

        var usageTask = _api.GetStandardUsageAsync();
        var supporterTask = _api.GetSupporterStatusAsync();
        await Task.WhenAll(usageTask, supporterTask);

        // Both already completed by WhenAll; awaiting (rather than .Result) keeps the exception shape
        // identical and leaves no blocking accessor behind.
        var usage = await usageTask;
        bool isSupporter = (await supporterTask)?.IsSupporter == true;

        foreach (var row in standardRows)
        {
            row.IsSupporter = isSupporter;
            if (usage is null) continue;
            row.StatsText = isSupporter
                ? $"{usage.Used} / {Resources.Strings.Add_Unlimited}"
                : $"{usage.Used}/{usage.Limit}";
        }
    }

    // ── Downloads ───────────────────────────────────────────────────

    /// <summary>
    /// Base-game manifest bundle: hand the work to <see cref="DownloadQueue"/> and wait for it to settle.
    /// </summary>
    /// <remarks>
    /// <para>The fetch and the install now live in <see cref="ManifestJobFactory"/>, shared with the plugin
    /// add service and the HTTP bridge — this method only decides WHAT to enqueue and how to report the
    /// outcome on this page. Awaiting <see cref="DownloadItem.Completion"/> keeps the contract callers
    /// already depend on: <see cref="ProtocolInstall"/>'s silent variant reads InstallStatus straight after
    /// awaiting this, and would otherwise report on a download that had not started.</para>
    ///
    /// <para>The old <c>Sources.Any(s =&gt; s.IsDownloading)</c> gate is gone. The queue dedupes on the
    /// job's appid key, so a second click joins the running item instead of being silently dropped — and,
    /// unlike the old gate, that also holds across pages and across the plugin.</para>
    /// </remarks>
    public async Task DownloadFromSourceAsync(SourceRowViewModel source, CancellationToken ct = default)
    {
        if (Details is null) return;

        // Hubcap downloads use the user's OWN key and never touch lua.tools, so a guest with a key
        // configured can download without signing in. Every other source still needs a lua.tools account.
        bool hubcapWithKey = source.NeedsKey && !string.IsNullOrEmpty(_settings.HubcapApiKey);
        if (!hubcapWithKey && await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Download)) return;

        Error = null;
        LastDownload = null;
        InstallStatus = null;
        long appId = Details.AppId;
        // Captured now: by the time the download reaches the gate the page may be showing another game.
        string gameName = Details.Name;

        var job = _jobs.CreateManifestJob(
            appId, source.Name, source.NeedsKey, gameName,
            // A silent/headless install has no surfaced window to confirm on, so it overwrites — the same
            // rule the inline path used, just expressed as "this job has no gate".
            confirm: _silentInstall ? null : (file, _, gateCt) => ConfirmOverwriteAsync(file, appId, gameName, gateCt),
            onFinished: (item, result) => ReportQueued(item, result, source.NeedsKey),
            onReveal: () => NavigateToAdd?.Invoke());

        // Nothing to report per-source beyond "it is in the queue": the bar that used to sit here went
        // indeterminate the moment the queue owned the bytes, which made it a second, emptier copy of the
        // real one. The row now shows a "Queued" line and a link to the page that has the live figures.
        source.IsDownloading = true;
        try { await _queue.Enqueue(job).Completion; }
        finally { source.IsDownloading = false; }
    }

    /// <summary>Project a settled queue item onto this page's result banner.</summary>
    private void ReportQueued(DownloadItem item, JobResult? result, bool needsKey)
    {
        if (result is null)
        {
            // Cancelled, or failed before the install phase. The item carries the reason either way.
            InstallFailed = item.Status is DownloadStatus.Failed;
            InstallStatus = item.Status is DownloadStatus.Failed ? null : item.Message;
            if (item.Status is DownloadStatus.Failed) Error = item.Message;
            return;
        }

        InstallFailed = !result.Ok;
        if (result.Ok) _installedAppId = item.AppId; // for the banner's Reveal, even after the search clears
        InstallStatus = result.Message;

        // The usage badge only moves once the download has actually happened, so it is refreshed here
        // rather than optimistically at enqueue time.
        _ = needsKey ? ApplyHubcapStateAsync() : RefreshStandardUsageAsync();
    }

    /// <summary>DLC lua: hand it to the queue like every other download.</summary>
    /// <remarks>
    /// Was the last path still downloading and installing inline, so a DLC unlock was invisible on the
    /// Downloads page and could run concurrently with a manifest install for the same appid. It now builds
    /// a job like <see cref="DownloadFromSourceAsync"/> does; the shared manifest dedupe key is what makes
    /// those two mutually exclusive. Awaiting Completion keeps IsGenerating meaningful for the button.
    /// </remarks>
    [RelayCommand]
    private async Task GenerateDlcAsync()
    {
        if (Details?.BaseAppId is null || IsGenerating) return;
        if (await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Download)) return;
        Error = null;
        LastDownload = null;
        InstallStatus = null;
        long appId = Details.AppId;

        var job = _jobs.CreateDlcJob(
            appId, Details.BaseAppId, Details.Name,
            // needsKey: false - a DLC generate is a lua.tools call, so the standard 25/day badge is the
            // one that has to move afterwards, exactly as the inline path refreshed it.
            onFinished: (item, result) => ReportQueued(item, result, needsKey: false),
            onReveal: () => NavigateToAdd?.Invoke());

        IsGenerating = true;
        try { await _queue.Enqueue(job).Completion; }
        finally { IsGenerating = false; }
    }

    /// <summary>Jump to the Downloads page, from a queued source row's link.</summary>
    [RelayCommand]
    private void OpenDownloads() => NavigateToDownloads?.Invoke();

    /// <summary>Set by App: bring the Downloads page up.</summary>
    public Action? NavigateToDownloads { get; set; }

    // ── Install + overwrite confirm ─────────────────────────────────

    /// <summary>
    /// The queue's confirmation gate: build the before/after diff, show the overlay, and answer with what
    /// the user chose. True proceeds with the install; false makes the queue discard the staged file.
    /// </summary>
    /// <remarks>
    /// Answers true without asking in the two cases where there is nothing to weigh — no lua installed for
    /// this game, or a download that cannot be parsed into a diff. Both used to install directly from
    /// inside this method; letting the gate return instead keeps a single install path.
    /// <para>The queue runs every download at once, so two updates can arrive here together. Each waits for
    /// its turn on the one overlay (<see cref="_confirmTurn"/>); before that, the second took the overlay
    /// over and the first never got an answer. A download cancelled while it waits is declined.</para>
    /// </remarks>
    internal async Task<bool> ConfirmOverwriteAsync(DownloadedFile file, long appId, string gameName, CancellationToken ct)
    {
        string? oldLuaPath = _installer.ReadInstalledLua(appId);
        if (oldLuaPath is null) return true; // nothing to overwrite

        try { await _confirmTurn.WaitAsync(ct); }
        catch (OperationCanceledException) { return false; }
        try
        {
            // Read again: the installed lua may have been removed while this download waited its turn.
            oldLuaPath = _installer.ReadInstalledLua(appId);
            return oldLuaPath is null || await ShowOverwriteDiffAsync(file, appId, oldLuaPath, gameName, ct);
        }
        finally { _confirmTurn.Release(); }
    }

    /// <summary>One overwrite overlay at a time: it holds a single diff and a single pending answer.</summary>
    private readonly SemaphoreSlim _confirmTurn = new(1, 1);

    /// <summary>Build the before/after diff, show it, and wait for the answer. Runs only while holding
    /// <see cref="_confirmTurn"/>, so the overlay fields below belong to this download alone.</summary>
    private async Task<bool> ShowOverwriteDiffAsync(
        DownloadedFile file, long appId, string oldLuaPath, string gameName, CancellationToken ct)
    {
        var oldLua = LuaFileParser.Parse(oldLuaPath, appId);
        // Bare-lua downloads (no zip wrapper) are parsed directly so the diff still works for those sources.
        var newLua = IsZip(file.FilePath)
            ? LuaInstaller.ParseZipLua(file.FilePath, appId)
            : LuaFileParser.Parse(file.FilePath, appId);
        if (newLua is null) return true; // can't diff — install rather than block on an unanswerable prompt

        var diff = LuaFileParser.Diff(oldLua, newLua);

        // Names from caches + one steamcmd call (cached per app) → real names, sizes, OS, language.
        await _appList.EnsureLoadedAsync();
        _depotsById = await BuildDepotLookupAsync(appId);
        // The row builders below call the synchronous GetCached; warm it off the UI thread first.
        var depots = _depotsById; // the lambda runs lazily on a pool thread: capture the field once
        await _appInfo.PreloadAsync(diff.Added.Concat(diff.Removed)
            .SelectMany(e => new[] { e.Id, depots.GetValueOrDefault(e.Id)?.DlcAppId ?? e.Id }));
        DiffAdded = diff.Added.Select(ToDiffRow).ToList();
        DiffRemoved = diff.Removed.Select(ToDiffRow).ToList();
        ConfirmTitle = string.Format(Resources.Strings.Add_Confirm_Replace,
            string.IsNullOrWhiteSpace(gameName) ? appId.ToString() : gameName);
        ConfirmNoChanges = diff.HasChanges ? null : Resources.Strings.Add_Confirm_NoChanges;

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingConfirm = gate;
        IsConfirmingOverwrite = true;

        // A cancel from the Downloads page has to take the overlay down too, or it would sit there
        // answering for an item that no longer exists.
        using var registration = ct.Register(() =>
        {
            // Only this download's overlay comes down: another one may already be on screen.
            if (ReferenceEquals(_pendingConfirm, gate)) IsConfirmingOverwrite = false;
            gate.TrySetResult(false);
        });

        // Lazily resolve any DLC rows still showing a bare id via appdetails, then rebuild.
        var unnamed = diff.Added.Concat(diff.Removed)
            .Where(e => DiffDisplayName(e) is null)
            .Select(e => e.Id).Distinct().ToList();
        if (unnamed.Count > 0)
        {
            await Parallel.ForEachAsync(unnamed, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (id, _) => await _appInfo.ResolveAsync(id));
            if (IsConfirmingOverwrite && ReferenceEquals(_pendingConfirm, gate))
            {
                DiffAdded = diff.Added.Select(ToDiffRow).ToList();
                DiffRemoved = diff.Removed.Select(ToDiffRow).ToList();
            }
        }

        return await gate.Task;
    }

    [RelayCommand]
    private void ConfirmOverwrite() => SettleConfirm(true);

    [RelayCommand]
    private void CancelOverwrite()
    {
        SettleConfirm(false);
        // The queue deletes the staged file it is holding; this page only reports the choice.
        InstallStatus = Resources.Strings.Add_Status_Cancelled;
        InstallFailed = false;
    }

    private void SettleConfirm(bool proceed)
    {
        IsConfirmingOverwrite = false;
        _pendingConfirm?.TrySetResult(proceed);
        _pendingConfirm = null;
    }

    /// <summary>True if the file begins with the ZIP local-file-header magic (PK\x03\x04). A bare .lua
    /// (or any non-zip the server returned under a .zip name) returns false → install it as a loose lua.</summary>
    private static bool IsZip(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> sig = stackalloc byte[4];
            return fs.Read(sig) == 4 && sig[0] == 0x50 && sig[1] == 0x4B && sig[2] == 0x03 && sig[3] == 0x04;
        }
        catch { return false; }
    }

    /// <summary>Fetch the app's depots from steamcmd (cached) and index by depot id + dlcappid.</summary>
    private async Task<IReadOnlyDictionary<long, ContentDepot>> BuildDepotLookupAsync(long appId)
    {
        var map = new Dictionary<long, ContentDepot>();
        var info = await _depotInfo.GetAsync(appId);
        if (info is null) return map;
        foreach (var d in info.Depots)
        {
            map[d.Id] = d;
            if (d.DlcAppId is { } dlc) map[dlc] = d;
        }
        return map;
    }

    /// <summary>Real Steam name for a lua entry (DLC name from caches, or lua comment); null if unknown.</summary>
    private string? DiffDisplayName(LuaEntry e)
    {
        var d = _depotsById.GetValueOrDefault(e.Id);
        if (d?.DlcAppId is { } dlc)
        {
            string? steamName = _appList.GetName(dlc) ?? _appInfo.GetCached(dlc)?.Name;
            if (steamName is not null) return steamName;
        }
        return _appList.GetName(e.Id) ?? _appInfo.GetCached(e.Id)?.Name ?? e.Comment;
    }

    /// <summary>Enriched diff row: real name + "id · size · OS · lang" + DLC/SHARED chip + SteamDB link.</summary>
    private DiffRow ToDiffRow(LuaEntry e)
    {
        var d = _depotsById.GetValueOrDefault(e.Id);
        bool isDlc = d?.IsDlc ?? false;
        bool isShared = d?.IsShared ?? false;

        string title = DiffDisplayName(e)
            ?? (isDlc ? string.Format(Resources.Strings.Manage_DlcName, d!.DlcAppId)
                : isShared ? Resources.Strings.Manage_SharedDepot
                : e.HasKey ? Resources.Strings.Manage_Depot
                : string.Format(Resources.Strings.Manage_DlcName, e.Id));

        var meta = new List<string> { e.Id.ToString() };
        if (d is { Size: > 0 }) meta.Add(FormatSize(d.Size));
        if (!string.IsNullOrWhiteSpace(d?.Os)) meta.Add(PrettyOs(d!.Os!));
        if (!string.IsNullOrWhiteSpace(d?.Language)) meta.Add(d!.Language!);

        string url = d?.DlcAppId is { } dlcId
            ? $"https://steamdb.info/app/{dlcId}/"
            : $"https://steamdb.info/depot/{e.Id}/";

        return new DiffRow(title, string.Join("  ·  ", meta), isDlc, isShared, url);
    }

    [RelayCommand]
    private static void OpenSteamDb(DiffRow row) => SteamService.OpenUrl(row.SteamDbUrl);

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        double gb = bytes / 1024d / 1024d / 1024d;
        if (gb >= 1) return $"{gb:0.##} GB";
        return $"{bytes / 1024d / 1024d:0.#} MB";
    }

    private static string PrettyOs(string os) => os switch
    {
        "windows" => "Windows",
        "macos" or "macosx" => "macOS",
        "linux" => "Linux",
        _ => os
    };

    /// <summary>The install banner's "Reveal" → open this game in the Manage detail view.</summary>
    [RelayCommand]
    private void RevealInstalled()
    {
        if ((_installedAppId ?? Details?.AppId) is { } appId) NavigateToGame?.Invoke(appId);
    }

    // ── Helpers ─────────────────────────────────────────────────────

    private void ResetResults()
    {
        Sources.Clear();
        SourcesLoaded = false;
        DlcInfo = null;
        DlcDepots.Clear();
        Error = null;
        LastDownload = null;
    }

    /// <summary>
    /// Extract an appid from a Steam/SteamDB store URL (…/app/&lt;id&gt;), or from a bare number of 5+
    /// digits. Short numbers go through normal title search instead — game titles like "007", "500"
    /// or "1942" are numbers too. Tradeoff: very old games with short appids (e.g. 500 = Left 4 Dead)
    /// won't auto-resolve from a bare number and must be searched or pasted as a URL.
    /// </summary>
    private static string? ExtractAppId(string input)
    {
        string trimmed = input.Trim();
        if (Regex.IsMatch(trimmed, @"^\d{5,}$")) return trimmed;
        var m = Regex.Match(trimmed, @"/app/(\d+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
}
