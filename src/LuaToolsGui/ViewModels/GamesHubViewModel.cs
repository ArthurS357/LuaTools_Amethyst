using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

/// <summary>Top-level tab selection inside the unified Games hub, in on-screen (and Tab key) order.</summary>
public enum GamesTab
{
    Add,
    Manage,
    Downloads,
    Vault,
}

/// <summary>Coordinates active tab state, the hideable header and the live queue badge between the Add, Manage,
/// Downloads and Vault subviews.</summary>
public sealed partial class GamesHubViewModel : ObservableObject, IDisposable
{
    private readonly DownloadQueue? _queue;
    private readonly SettingsService? _settings;
    private bool _disposed;

    /// <summary>
    /// Optional <paramref name="queue"/> lets isolated view/shell tests construct the hub without standing up
    /// the download scheduler; when wired through DI, the Downloads tab badge reflects <see cref="DownloadQueue.ActiveCount"/> live.
    /// No <paramref name="settings"/>: the header starts expanded and the choice is not saved.
    /// </summary>
    public GamesHubViewModel(DownloadQueue? queue = null, SettingsService? settings = null)
    {
        _queue = queue;
        _settings = settings;
        _isHeaderCollapsed = settings?.GamesHeaderCollapsed ?? false;
        if (_queue is not null)
        {
            _activeDownloadsCount = _queue.ActiveCount;
            _queue.StateChanged += OnQueueChanged;
            _queue.Items.CollectionChanged += OnQueueItemsChanged;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAddTab))]
    [NotifyPropertyChangedFor(nameof(IsManageTab))]
    [NotifyPropertyChangedFor(nameof(IsDownloadsTab))]
    [NotifyPropertyChangedFor(nameof(IsVaultTab))]
    [NotifyPropertyChangedFor(nameof(CompactHeaderText))]
    private GamesTab _selectedTab = GamesTab.Add;

    /// <summary>Title, subtitle and tabs hidden down to one line (saved in settings.json).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderToggleLabel))]
    private bool _isHeaderCollapsed;

    partial void OnIsHeaderCollapsedChanged(bool value)
    {
        if (_settings is not null) _settings.GamesHeaderCollapsed = value;
    }

    [RelayCommand]
    private void ToggleHeader() => IsHeaderCollapsed = !IsHeaderCollapsed;

    /// <summary>Accessible name / tooltip of the hide / show button: says what a click does.</summary>
    public string HeaderToggleLabel => IsHeaderCollapsed ? Resources.Strings.Hub_Header_Show : Resources.Strings.Hub_Header_Hide;

    /// <summary>The one-line strip shown while the header is hidden: "Games · Manage". The tab bar and its badge
    /// are hidden then, so live downloads are named here: "Games · Manage · Downloads · 3".</summary>
    public string CompactHeaderText => SelectedTab switch
    {
        GamesTab.Downloads => $"{Resources.Strings.Nav_Games} · {DownloadsTabLabel}",
        GamesTab.Manage => WithDownloads($"{Resources.Strings.Nav_Games} · {ManageTabLabel}"),
        GamesTab.Vault => WithDownloads($"{Resources.Strings.Nav_Games} · {VaultTabLabel}"),
        _ => WithDownloads($"{Resources.Strings.Nav_Games} · {AddTabLabel}"),
    };

    private string WithDownloads(string text) => HasActiveDownloads ? $"{text} · {DownloadsTabLabel}" : text;

    public bool IsAddTab
    {
        get => SelectedTab == GamesTab.Add;
        set { if (value) SelectedTab = GamesTab.Add; }
    }

    public bool IsManageTab
    {
        get => SelectedTab == GamesTab.Manage;
        set { if (value) SelectedTab = GamesTab.Manage; }
    }

    public bool IsDownloadsTab
    {
        get => SelectedTab == GamesTab.Downloads;
        set { if (value) SelectedTab = GamesTab.Downloads; }
    }

    public bool IsVaultTab
    {
        get => SelectedTab == GamesTab.Vault;
        set { if (value) SelectedTab = GamesTab.Vault; }
    }

    /// <summary>Number of queued, active, paused, or confirmation-waiting downloads.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveDownloads))]
    [NotifyPropertyChangedFor(nameof(ActiveDownloadsBadgeText))]
    [NotifyPropertyChangedFor(nameof(DownloadsTabLabel))]
    [NotifyPropertyChangedFor(nameof(GamesNavLabel))]
    [NotifyPropertyChangedFor(nameof(CompactHeaderText))]
    private int _activeDownloadsCount;

    public bool HasActiveDownloads => ActiveDownloadsCount > 0;

    public string ActiveDownloadsBadgeText =>
        ActiveDownloadsCount > 99 ? "99+" : ActiveDownloadsCount.ToString(CultureInfo.InvariantCulture);

    public string AddTabLabel => Resources.Strings.Nav_Add;

    /// <summary>Accessible name / tooltip of the Downloads tab: reads the active count alongside the label.</summary>
    public string DownloadsTabLabel =>
        HasActiveDownloads ? $"{Resources.Strings.Nav_Downloads} · {ActiveDownloadsCount}" : Resources.Strings.Nav_Downloads;

    public string ManageTabLabel => Resources.Strings.Nav_Manage;

    public string VaultTabLabel => Resources.Strings.Nav_Vault;

    /// <summary>Accessible name / tooltip of the Games sidebar item.</summary>
    public string GamesNavLabel =>
        HasActiveDownloads ? $"{Resources.Strings.Nav_Games} · {ActiveDownloadsCount}" : Resources.Strings.Nav_Games;

    private void OnQueueChanged() => RefreshActiveDownloads();

    private void OnQueueItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshActiveDownloads();

    private void RefreshActiveDownloads()
    {
        if (_queue is null || _disposed) return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            ActiveDownloadsCount = _queue.ActiveCount;
        else
            dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    ActiveDownloadsCount = _queue.ActiveCount;
            });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_queue is not null)
        {
            _queue.StateChanged -= OnQueueChanged;
            _queue.Items.CollectionChanged -= OnQueueItemsChanged;
        }
    }
}
