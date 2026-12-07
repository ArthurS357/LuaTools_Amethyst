using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>What this machine already has for an appid, from local data only (stplug-in + the offline catalog).</summary>
public enum LocalOwnership
{
    None,
    InVault,
    Installed,
}

/// <summary>What the Add page's search box was given, detected as the user types.</summary>
public enum SearchInputKind
{
    None,
    AppId,
    StoreLink,
    Name,
}

/// <summary>A game tile on the Add page (featured card, spotlight, search row): cover, App ID and local status.</summary>
public abstract partial class GameTileItem(long appId, string name) : ObservableObject
{
    public long AppId { get; } = appId;
    public string Name { get; } = name;
    public string AppIdText => AppId.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty] private ImageSource? _coverImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnership))]
    [NotifyPropertyChangedFor(nameof(IsInstalled))]
    [NotifyPropertyChangedFor(nameof(OwnershipLabel))]
    private LocalOwnership _ownership;

    public bool HasOwnership => Ownership != LocalOwnership.None;
    public bool IsInstalled => Ownership == LocalOwnership.Installed;
    public string? OwnershipLabel => DownloadViewModel.OwnershipLabelOf(Ownership);

    /// <summary>Set by the first cover resolution: Loaded and DataContextChanged both fire for one realization.</summary>
    internal bool CoverRequested { get; set; }
}

/// <summary>
/// 1.10.1 Add-page discovery: the top-seller spotlight, the detected search mode, the local "installed / in the
/// offline vault" status on every tile, and the one-click App ID copy and store page. No network: the status is a
/// snapshot of stplug-in and the offline catalog, read off the UI thread and refreshed on every install.
/// </summary>
public partial class DownloadViewModel
{
    /// <summary>How many top sellers the spotlight cycles through.</summary>
    internal const int SpotlightCount = 5;

    private HashSet<long> _installedIds = [];
    private HashSet<long> _vaultIds = [];
    private readonly HashSet<long> _installedDuringScan = [];

    /// <summary>Tests swap the clipboard (it is process-global and another app may hold it).</summary>
    internal Action<string>? SetClipboardText { get; set; }

    internal static string? OwnershipLabelOf(LocalOwnership ownership) => ownership switch
    {
        LocalOwnership.Installed => Resources.Strings.Manage_Badge_Installed,
        LocalOwnership.InVault => Resources.Strings.Add_Badge_InVault,
        _ => null,
    };

    internal LocalOwnership OwnershipOf(long appId) =>
        _installedIds.Contains(appId) ? LocalOwnership.Installed
        : _vaultIds.Contains(appId) ? LocalOwnership.InVault
        : LocalOwnership.None;

    /// <summary>Re-read what is installed and what the offline catalog holds (local disk, off the UI thread), then
    /// restamp every tile. Called when the page appears and after the featured strips load.</summary>
    public async Task RefreshOwnershipAsync()
    {
        try
        {
            var backups = _backups;
            await OnUiAsync(_installedDuringScan.Clear); // the set is only touched on the UI thread
            var (installed, vaulted) = await Task.Run(() => (_installer.InstalledAppIds(), backups?.LocalPackageAppIds() ?? []));
            await OnUiAsync(() =>
            {
                installed.UnionWith(_installedDuringScan); // an install that landed mid-scan is newer than the listing
                _installedIds = installed;
                _vaultIds = vaulted;
                ApplyOwnership();
            });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"Download: local status scan failed: {ex.GetType().Name}"); // badges stay as they were
        }
    }

    /// <summary>Every lua install passes through LuaInstaller.Installed: mark that game installed right away.</summary>
    private void OnLuaInstalled(long appId) => _ = OnUiAsync(() =>
    {
        _installedIds.Add(appId);
        _installedDuringScan.Add(appId);
        ApplyOwnership();
    });

    private void ApplyOwnership()
    {
        foreach (var tile in TopSellers.Concat<GameTileItem>(NewReleases).Concat(SearchResults))
            tile.Ownership = OwnershipOf(tile.AppId);
        DetailsOwnership = Details is null ? LocalOwnership.None : OwnershipOf(Details.AppId);
    }

    // ── Direct-resolution card (the details card) ──────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsOwnershipLabel))]
    [NotifyPropertyChangedFor(nameof(DetailsIsNew))]
    private LocalOwnership _detailsOwnership;

    /// <summary>Installed / In the offline vault / New: the details card always says which.</summary>
    public string DetailsOwnershipLabel => OwnershipLabelOf(DetailsOwnership) ?? Resources.Strings.Add_Badge_New;

    public bool DetailsIsNew => DetailsOwnership == LocalOwnership.None;

    // ── Search mode ─────────────────────────────────────────────────

    public SearchInputKind SearchMode => ClassifySearch(SearchText);
    public bool HasSearchMode => SearchMode != SearchInputKind.None;

    public string? SearchModeLabel => SearchMode switch
    {
        SearchInputKind.AppId => Resources.Strings.Add_Mode_AppId,
        SearchInputKind.StoreLink => Resources.Strings.Add_Mode_Link,
        SearchInputKind.Name => Resources.Strings.Add_Mode_Name,
        _ => null,
    };

    /// <summary>Mirrors <see cref="ExtractAppId"/>: a bare number of 5+ digits is an App ID, a Steam/SteamDB
    /// <c>/app/&lt;id&gt;</c> link is a link, anything else is a title search.</summary>
    internal static SearchInputKind ClassifySearch(string? input)
    {
        string trimmed = input?.Trim() ?? "";
        if (trimmed.Length == 0) return SearchInputKind.None;
        if (Regex.IsMatch(trimmed, @"^\d{5,}$")) return SearchInputKind.AppId;
        return Regex.IsMatch(trimmed, @"/app/\d+", RegexOptions.IgnoreCase) ? SearchInputKind.StoreLink : SearchInputKind.Name;
    }

    /// <summary>True once the online search for the current text has answered (cleared on every keystroke).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    private bool _searchSettled;

    /// <summary>A title search that found nothing online or offline: the empty state points at the import zone.</summary>
    public bool ShowNoResults =>
        SearchSettled && !IsSearching && SearchMode == SearchInputKind.Name
        && SearchResults.Count == 0 && !HasLocalResults && !HasDetails;

    // ── Spotlight (top sellers #1..#5) ──────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spotlight))]
    [NotifyPropertyChangedFor(nameof(SpotlightRankText))]
    private int _spotlightIndex;

    private int SpotlightSize => Math.Min(SpotlightCount, TopSellers.Count);

    public FeaturedItem? Spotlight => SpotlightSize == 0 ? null : TopSellers[Math.Clamp(SpotlightIndex, 0, SpotlightSize - 1)];
    public bool HasSpotlight => SpotlightSize > 0;
    public bool CanCycleSpotlight => SpotlightSize > 1;

    public string SpotlightRankText => string.Format(CultureInfo.CurrentCulture, Resources.Strings.Add_Spotlight_Rank,
        Math.Clamp(SpotlightIndex, 0, Math.Max(0, SpotlightSize - 1)) + 1);

    partial void OnSpotlightIndexChanged(int value) => ResolveFeaturedCover(Spotlight);

    [RelayCommand]
    private void NextSpotlight()
    {
        if (CanCycleSpotlight) SpotlightIndex = (SpotlightIndex + 1) % SpotlightSize;
    }

    [RelayCommand]
    private void PreviousSpotlight()
    {
        if (CanCycleSpotlight) SpotlightIndex = (SpotlightIndex - 1 + SpotlightSize) % SpotlightSize;
    }

    private void NotifySpotlightChanged()
    {
        OnPropertyChanged(nameof(HasSpotlight));
        OnPropertyChanged(nameof(CanCycleSpotlight));
        OnPropertyChanged(nameof(Spotlight));
        OnPropertyChanged(nameof(SpotlightRankText));
        ResolveFeaturedCover(Spotlight);
    }

    // ── One-click actions ───────────────────────────────────────────

    /// <summary>Copy an App ID (the pills on cards, rows and the details card); the toast is the feedback.</summary>
    [RelayCommand]
    private void CopyAppId(long appId)
    {
        if (appId <= 0) return;
        string text = appId.ToString(CultureInfo.InvariantCulture);
        try
        {
            (SetClipboardText ?? Clipboard.SetText)(text);
            _toast.Show(Resources.Strings.Manage_Action_CopyAppId,
                string.Format(CultureInfo.CurrentCulture, Resources.Strings.Common_AppIdCopied, text));
        }
        catch (ExternalException)
        {
            _toast.Show(Resources.Strings.Manage_Action_CopyAppId, Resources.Strings.Downloads_Err_ClipboardBusy, error: true);
        }
    }

    /// <summary>The Steam client's own store page (steam://, the same link Manage opens): no web endpoint.</summary>
    [RelayCommand]
    private static void OpenStorePage(long appId)
    {
        if (appId > 0) SteamService.OpenUrl($"steam://store/{appId}");
    }

    // ── Offline package thumbnails ──────────────────────────────────

    /// <summary>The cover CoverCache already holds (decoded or on disk). No URL is given, so nothing is fetched.</summary>
    internal Task ResolveLocalCoverAsync(LocalPackageRowViewModel row, CancellationToken ct = default) =>
        row.CoverImage is not null
            ? Task.CompletedTask
            : ResolveCoverAsync(row.AppId, remoteUrl: null, persistRemote: false,
                () => row.CoverImage is null && LocalResults.Contains(row), img => row.CoverImage = img, ct);
}
