using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public sealed class LuaCompareRowViewModel(LuaCompareRow row)
{
    public LuaCompareRow Row { get; } = row;
    public string IdText => Row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string? Name => Row.Name;
    public string? Detail => Row.Detail;
    public bool IsAdded => Row.Change == LuaCompareChange.Added;
    public bool IsRemoved => Row.Change == LuaCompareChange.Removed;

    public string KindLabel => Row.Kind switch
    {
        LuaCompareKind.Depot => Strings.Compare_Kind_Depot,
        LuaCompareKind.Dlc => Strings.Compare_Kind_Dlc,
        _ => Strings.Compare_Kind_Pin,
    };

    public string ChangeLabel => Row.Change switch
    {
        LuaCompareChange.Added => Strings.Compare_Added,
        LuaCompareChange.Removed => Strings.Compare_Removed,
        _ => Strings.Compare_Changed,
    };
}

/// <summary>Depots comparator overlay: the active lua against a stored preset or the vault copy. Read-only.</summary>
public sealed partial class LuaCompareViewModel : ObservableObject
{
    public ObservableCollection<LuaCompareRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _header = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isIdentical;

    public void Open(string otherLabel, string activeText, string otherText, long appId)
    {
        var rows = LuaCompare.Compare(LuaFileParser.ParseText(activeText, appId), LuaFileParser.ParseText(otherText, appId));
        Rows.Clear();
        foreach (var row in rows) Rows.Add(new LuaCompareRowViewModel(row));
        Header = string.Format(Strings.Compare_Header, otherLabel);
        IsIdentical = rows.Count == 0;
        Summary = IsIdentical
            ? Strings.Compare_Identical
            : string.Format(Strings.Compare_Summary,
                rows.Count(r => r.Change == LuaCompareChange.Added),
                rows.Count(r => r.Change == LuaCompareChange.Removed),
                rows.Count(r => r.Change == LuaCompareChange.Changed));
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;
}
