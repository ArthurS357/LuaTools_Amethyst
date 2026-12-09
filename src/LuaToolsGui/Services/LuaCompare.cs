namespace LuaToolsGui.Services;

public enum LuaCompareKind { Depot, Dlc, Pin }

public enum LuaCompareChange { Added, Removed, Changed }

/// <summary>One difference between the active lua and a compared copy. <see cref="LuaCompareChange.Added"/> means
/// "in the compared copy, not in the active lua": what applying that copy would add.</summary>
public sealed record LuaCompareRow(LuaCompareKind Kind, LuaCompareChange Change, long Id, string? Name, string? Detail);

/// <summary>Depot, DLC and locked-manifest (<c>setManifestid</c>) differences between two parsed luas.</summary>
public static class LuaCompare
{
    public static IReadOnlyList<LuaCompareRow> Compare(LuaContents active, LuaContents other)
    {
        var rows = new List<LuaCompareRow>();
        var activeById = active.Entries.ToDictionary(e => e.Id);
        var otherById = other.Entries.ToDictionary(e => e.Id);

        foreach (var e in other.Entries.Where(e => !activeById.ContainsKey(e.Id)))
            rows.Add(new(KindOf(e, other.BaseAppId), LuaCompareChange.Added, e.Id, e.Comment, null));
        foreach (var e in active.Entries.Where(e => !otherById.ContainsKey(e.Id)))
            rows.Add(new(KindOf(e, active.BaseAppId), LuaCompareChange.Removed, e.Id, e.Comment, null));

        foreach (long id in active.ActivePins.Keys.Union(other.ActivePins.Keys).Order())
        {
            bool inActive = active.ActivePins.TryGetValue(id, out string? was);
            bool inOther = other.ActivePins.TryGetValue(id, out string? now);
            string? name = (otherById.GetValueOrDefault(id) ?? activeById.GetValueOrDefault(id))?.Comment;
            if (inActive && inOther && was != now)
                rows.Add(new(LuaCompareKind.Pin, LuaCompareChange.Changed, id, name, $"{was} → {now}"));
            else if (inOther && !inActive)
                rows.Add(new(LuaCompareKind.Pin, LuaCompareChange.Added, id, name, now));
            else if (inActive && !inOther)
                rows.Add(new(LuaCompareKind.Pin, LuaCompareChange.Removed, id, name, was));
        }
        return rows;
    }

    private static LuaCompareKind KindOf(LuaEntry e, long baseAppId) =>
        e.HasKey || e.Id == baseAppId ? LuaCompareKind.Depot : LuaCompareKind.Dlc;
}
