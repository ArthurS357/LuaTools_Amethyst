using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>One palette row: a page, an action or a game target. <see cref="Run"/> executes it (after the palette closes).</summary>
public sealed record PaletteEntry(string Title, string Kind, Action Run, string? Detail = null);

/// <summary>
/// Ctrl+P: instant, local search over pages, quick actions and installed games. The app supplies the static
/// entries (<see cref="Commands"/>), the game list (<see cref="Games"/>) and how to open a game in Manage or
/// Depots. Nothing here touches the network or the disk except through those delegates.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
    public const int MaxResults = 50;

    private int _openVersion;
    private IReadOnlyList<(long AppId, string Name)> _games = [];

    public Func<IReadOnlyList<PaletteEntry>>? Commands { get; set; }
    public Func<IReadOnlyList<(long AppId, string Name)>>? Games { get; set; }
    public Action<long>? OpenInManage { get; set; }
    public Action<long>? OpenInDepots { get; set; }

    public ObservableCollection<PaletteEntry> Results { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _query = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected))]
    private int _selectedIndex = -1;

    public PaletteEntry? Selected => SelectedIndex >= 0 && SelectedIndex < Results.Count ? Results[SelectedIndex] : null;
    public bool IsEmpty => Results.Count == 0;

    partial void OnQueryChanged(string value) => Refresh();

    [RelayCommand]
    public async Task OpenAsync()
    {
        int version = ++_openVersion;
        Query = "";
        IsOpen = true;
        Refresh();
        if (Games is { } games)
        {
            IReadOnlyList<(long AppId, string Name)> loaded = [];
            try
            {
                loaded = await Task.Run(games);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Log($"palette: could not read installed games: {ex.GetType().Name}");
            }
            if (version != _openVersion || !IsOpen) return;
            _games = loaded;
            Refresh();
        }
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0) return;
        SelectedIndex = ((SelectedIndex < 0 ? 0 : SelectedIndex + delta) % Results.Count + Results.Count) % Results.Count;
    }

    /// <summary>Close, then run the highlighted row (closing first: the row may open another modal).</summary>
    [RelayCommand]
    public void RunSelected()
    {
        if (Selected is not { } entry) return;
        Close();
        entry.Run();
    }

    internal void Refresh()
    {
        Results.Clear();
        string q = Query.Trim();
        foreach (var entry in Commands?.Invoke() ?? [])
            if (Matches(entry.Title, q) || Matches(entry.Kind, q))
                Results.Add(entry);

        if (q.Length > 0)
        {
            foreach (var (appId, name) in _games)
            {
                if (Results.Count >= MaxResults) break;
                string id = appId.ToString(CultureInfo.InvariantCulture);
                if (!Matches(name, q) && !id.StartsWith(q, StringComparison.Ordinal)) continue;
                if (OpenInManage is { } manage) Results.Add(new PaletteEntry(name, Strings.Palette_Game_Manage, () => manage(appId), id));
                if (OpenInDepots is { } depots) Results.Add(new PaletteEntry(name, Strings.Palette_Game_Depots, () => depots(appId), id));
            }
        }

        while (Results.Count > MaxResults) Results.RemoveAt(Results.Count - 1);
        SelectedIndex = Results.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Every space-separated word of <paramref name="query"/> appears in <paramref name="text"/>, ignoring
    /// case and accents ("config" finds "Configurações").</summary>
    internal static bool Matches(string text, string query)
    {
        if (query.Length == 0) return true;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        foreach (string word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (compare.IndexOf(text, word, options) < 0) return false;
        return true;
    }
}
