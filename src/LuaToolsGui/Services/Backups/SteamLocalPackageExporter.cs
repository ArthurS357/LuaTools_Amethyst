using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services.Backups;

/// <summary>Why a local package was not written. Never carries a key or any config.vdf text.</summary>
public enum LocalPackageFailure
{
    None,
    BackupDisabled,
    SteamNotFound,
    NotInstalled,
    MissingManifest,
    MissingKey,
    /// <summary>The game already has a different backup with manifests (or one that does not verify): kept.</summary>
    ExistingBackup,
    WriteFailed,
}

/// <summary>The outcome of <see cref="SteamLocalPackageExporter.Export"/>. <see cref="DepotId"/> names the depot
/// that blocked it (missing manifest or key); <see cref="DepotCount"/> is how many depots a success packaged.</summary>
public sealed record LocalPackageResult(LocalPackageFailure Failure, int DepotCount = 0, long? DepotId = null)
{
    public bool Ok => Failure == LocalPackageFailure.None;
}

/// <summary>One depot Steam reports as installed for an app: its pinned manifest and, for a DLC depot, the DLC.</summary>
internal readonly record struct InstalledDepot(long DepotId, string ManifestId, long? DlcAppId);

/// <summary>
/// Builds a manifest package for a game Steam already has installed, from Steam's own files only:
/// <c>steamapps\appmanifest_&lt;appid&gt;.acf</c> (installed depots and their manifest ids),
/// <c>depotcache\&lt;depot&gt;_&lt;manifest&gt;.manifest</c> and the depot keys in <c>config\config.vdf</c>, with the
/// installed <c>config\stplug-in\&lt;appid&gt;.lua</c> as a second key source for depots config.vdf lacks.
/// </summary>
/// <remarks>
/// <para><b>Read-only and offline.</b> Steam files are only read (shared), nothing touches the network.</para>
///
/// <para><b>Fail-closed.</b> Every installed depot must have both a whole manifest in depotcache and a key, or
/// nothing is written: a package missing one depot would restore a game that cannot start. The write itself is
/// <see cref="ManifestBackupStore.BackupGenerated"/>: same atomic zip + metadata.json as every backup, and it
/// re-checks every pinned manifest before writing. A different backup with manifests is never replaced; a lua-only
/// one is completed, keeping everything its lua unlocks.</para>
///
/// <para><b>Keys stay out of logs and messages.</b> They exist only in the lua bytes that go into the zip; the
/// result type carries ids and counts, and only the store's reason (never lua text) reaches the log.</para>
/// </remarks>
public static partial class SteamLocalPackageExporter
{
    [GeneratedRegex(@"^[0-9]{1,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ManifestIdRegex();

    /// <summary>Package <paramref name="appId"/> into <paramref name="destRoot"/>.</summary>
    /// <param name="acfPath">The app's appmanifest, or null when Steam has none (not installed).</param>
    /// <param name="stPlugInLuaPath"><c>config\stplug-in\&lt;appid&gt;.lua</c>: the second key source, read only for
    /// depots config.vdf has no key for (a game installed through a lua). Null to use config.vdf alone.</param>
    public static LocalPackageResult Export(
        long appId, string? acfPath, string depotCacheDir, string configVdfPath, string? stPlugInLuaPath,
        string destRoot, string? name)
    {
        if (appId is <= 0 or > uint.MaxValue || acfPath is null) return new(LocalPackageFailure.NotInstalled);

        var depots = ParseInstalledDepots(SteamLibraryService.ReadSharedText(acfPath));
        if (depots is not { Count: > 0 }) return new(LocalPackageFailure.NotInstalled);

        // An unreadable config.vdf is a Steam problem, not "depot X has no key".
        if (SteamLibraryService.ReadSharedText(configVdfPath) is not { } config) return new(LocalPackageFailure.SteamNotFound);
        var keys = new Dictionary<long, string>();
        foreach (var pair in SteamConfigVdf.ExtractKeys(config))
            keys[pair.DepotId] = pair.Key;
        if (depots.Any(d => !keys.ContainsKey(d.DepotId)))
            foreach (var entry in KeyedEntries(stPlugInLuaPath is null ? null : ReadUnlinked(stPlugInLuaPath), appId))
                keys.TryAdd(entry.Id, entry.Key!); // config.vdf wins: a lua key only fills a gap

        foreach (var d in depots)
        {
            string manifest = Path.Combine(depotCacheDir,
                $"{d.DepotId.ToString(CultureInfo.InvariantCulture)}_{d.ManifestId}.manifest");
            if (!ManifestFile.IsIntact(manifest, d.DepotId, d.ManifestId))
                return new(LocalPackageFailure.MissingManifest, DepotId: d.DepotId);
            if (!keys.ContainsKey(d.DepotId))
                return new(LocalPackageFailure.MissingKey, DepotId: d.DepotId);
        }

        byte[] lua = Encoding.UTF8.GetBytes(BuildLua(appId, depots, keys));
        if (HasOtherBackup(appId, lua, destRoot))
        {
            // A lua-only backup (no manifest) is completed, never narrowed: the new lua keeps, verbatim, every line of
            // the stored one that is not about an id this package declares (DLC unlocks, tokens, pins and keys of
            // depots this PC never installed, switched-off lines). The same merge over a backup with manifests that
            // comes out identical is this export's own earlier promotion: accepted like an identical package.
            // Anything else (a different backup with manifests, one that does not verify) is kept.
            if (ManifestBackupStore.ReadVerifiedLua(appId, destRoot) is not { } stored
                || CarriedLines(appId, depots, stored.Lua) is not { } carried)
                return new(LocalPackageFailure.ExistingBackup);
            lua = Encoding.UTF8.GetBytes(BuildLua(appId, depots, keys, carried));
            if (!stored.LuaOnly && HasOtherBackup(appId, lua, destRoot)) return new(LocalPackageFailure.ExistingBackup);
        }

        var outcome = ManifestBackupStore.BackupGenerated(
            appId, lua, depots.ToDictionary(static d => d.DepotId, static d => d.ManifestId), depotCacheDir, destRoot, name);
        if (!outcome.Failed) return new(LocalPackageFailure.None, DepotCount: depots.Count);
        // The store's reasons are fixed text, lua screening verdicts or I/O messages: never the lua or a key.
        AppLog.Log($"manifest backup: local package for {appId} not written: {outcome.Error}");
        return new(LocalPackageFailure.WriteFailed);
    }

    /// <summary>
    /// Whether <paramref name="destRoot"/> already holds a backup of this game that is not this exact lua. That
    /// backup is usually the stplug-in lua, which can unlock DLCs and carry keys this PC never installed:
    /// replacing it with the narrower generated one would lose them on the next restore, so it is kept.
    /// </summary>
    /// <remarks>Runs under <see cref="ManifestBackupService"/>'s gate, so no other backup pass races it.</remarks>
    private static bool HasOtherBackup(long appId, byte[] lua, string destRoot)
    {
        string appDir = Path.Combine(destRoot, appId.ToString(CultureInfo.InvariantCulture));
        if (!File.Exists(Path.Combine(appDir, ManifestBackupStore.MetadataFileName))
            && !File.Exists(Path.Combine(appDir, $"{appId.ToString(CultureInfo.InvariantCulture)}.zip")))
            return false;
        return !string.Equals(ManifestBackupStore.ReadMetadata(appDir, appId)?.LuaSha256,
            Convert.ToHexStringLower(SHA256.HashData(lua)), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A lua's active <c>addappid(id, 1, "key")</c> entries whose id and key are well formed (64 hex).
    /// Commented-out lines are not entries; anything malformed is skipped, never echoed.</summary>
    private static IEnumerable<LuaEntry> KeyedEntries(string? luaText, long appId) =>
        luaText is null ? [] : LuaFileParser.ParseText(luaText, appId).Entries
            .Where(static e => SteamConfigVdf.IsValidPair(e.Id.ToString(CultureInfo.InvariantCulture), e.Key));

    /// <summary>A Steam-side file's text, unless the path is a symlink or junction (it would read outside Steam).</summary>
    private static string? ReadUnlinked(string path) =>
        ManifestBackupStore.IsLink(path) ? null : SteamLibraryService.ReadSharedText(path);

    /// <summary>
    /// The stored lua's lines, verbatim, minus blanks, this generator's own headers and the lines about ids the
    /// generated lua declares (its key and pin supersede them, commented or not). Null when one line names both a
    /// declared id and another one: it cannot be split, so nothing is replaced.
    /// </summary>
    /// <remarks>Ids are read straight off every <c>addappid(</c>/<c>setManifestid(</c> call in the line, not through
    /// <see cref="LuaFileParser"/>: a line the parser does not match (two calls, a trailing <c>;</c>) must not slip a
    /// second, older key for an installed depot past this filter.</remarks>
    private static List<string>? CarriedLines(long appId, IReadOnlyList<InstalledDepot> depots, string storedLua)
    {
        var declared = depots.Select(static d => d.DepotId).Concat(depots.Select(static d => d.DlcAppId).OfType<long>())
            .Append(appId).ToHashSet();
        var carried = new List<string>();
        foreach (string raw in storedLua.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Trim() is "" or GeneratedHeader or KeptHeader) continue;
            var ids = LuaCallIdRegex().Matches(line).Select(static m => long.TryParse(m.Groups[1].Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : -1).ToList();
            int mine = ids.Count(declared.Contains);
            if (mine == 0) carried.Add(line);
            else if (mine < ids.Count) return null;
        }
        return carried;
    }

    [GeneratedRegex(@"(?:addappid|setmanifestid)\s*\(\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LuaCallIdRegex();

    private const string GeneratedHeader = "-- Generated by LuaTools from this PC's Steam installation";
    private const string KeptHeader = "-- Kept from the earlier lua-only backup";

    /// <summary>
    /// <c>AppState → InstalledDepots → &lt;depot&gt; → manifest</c> (and <c>dlcappid</c>). Null when the file is
    /// unreadable or any installed depot is malformed: a depot that cannot be read cannot be packaged, and
    /// skipping it would produce a partial package.
    /// </summary>
    internal static IReadOnlyList<InstalledDepot>? ParseInstalledDepots(string? acfText)
    {
        if (string.IsNullOrEmpty(acfText)) return null;
        if (Child(SteamConfigVdf.ParseVdf(acfText), "AppState") is not VdfNode.Section app) return null;
        if (Child(app, "InstalledDepots") is not VdfNode.Section installed) return [];

        var depots = new List<InstalledDepot>(installed.Children.Count);
        foreach (var (id, node) in installed.Children)
        {
            if (node is not VdfNode.Section depot || ParseId(id) is not { } depotId
                || Child(depot, "manifest") is not VdfNode.Leaf { Value: var gid } || !ManifestIdRegex().IsMatch(gid))
                return null;

            long? dlc = Child(depot, "dlcappid") is VdfNode.Leaf { Value: var raw } ? ParseId(raw) : null;
            depots.Add(new InstalledDepot(depotId, gid, dlc));
        }
        return depots;
    }

    /// <summary>The SteamTools lua for these depots: the app, its installed DLCs, then each depot's key and pin,
    /// then any <paramref name="carried"/> lines of a lua-only backup being completed (see <see cref="CarriedLines"/>).</summary>
    internal static string BuildLua(long appId, IReadOnlyList<InstalledDepot> depots, IReadOnlyDictionary<long, string> keys,
        IReadOnlyList<string>? carried = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(GeneratedHeader + "\n");
        sb.Append(inv, $"addappid({appId})\n");
        foreach (long dlc in depots.Select(static d => d.DlcAppId).OfType<long>().Where(d => d != appId).Distinct().Order())
            sb.Append(inv, $"addappid({dlc})\n");
        foreach (var d in depots.OrderBy(static d => d.DepotId))
        {
            sb.Append(inv, $"addappid({d.DepotId}, 1, \"{keys[d.DepotId]}\")\n");
            sb.Append(inv, $"setManifestid({d.DepotId}, \"{d.ManifestId}\", 0)\n");
        }
        if (carried is { Count: > 0 })
        {
            sb.Append(KeptHeader + "\n");
            foreach (string line in carried) sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    private static VdfNode? Child(VdfNode.Section section, string name) =>
        section.Children.FirstOrDefault(c => string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static long? ParseId(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id is > 0 and <= uint.MaxValue
            ? id : null;
}
