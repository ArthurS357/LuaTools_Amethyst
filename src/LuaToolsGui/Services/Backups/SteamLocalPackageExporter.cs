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
    /// <summary>The game already has a different backup (usually its stplug-in lua, which may unlock more): kept.</summary>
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
/// <c>depotcache\&lt;depot&gt;_&lt;manifest&gt;.manifest</c> and the depot keys in <c>config\config.vdf</c>.
/// </summary>
/// <remarks>
/// <para><b>Read-only and offline.</b> Steam files are only read (shared), nothing touches the network.</para>
///
/// <para><b>Fail-closed.</b> Every installed depot must have both a whole manifest in depotcache and a key, or
/// nothing is written: a package missing one depot would restore a game that cannot start. The write itself is
/// <see cref="ManifestBackupStore.BackupGenerated"/>: same atomic zip + metadata.json as every backup, and it
/// re-checks every pinned manifest before writing. A different backup of the same game is never replaced.</para>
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
    public static LocalPackageResult Export(
        long appId, string? acfPath, string depotCacheDir, string configVdfPath, string destRoot, string? name)
    {
        if (appId is <= 0 or > uint.MaxValue || acfPath is null) return new(LocalPackageFailure.NotInstalled);

        var depots = ParseInstalledDepots(SteamLibraryService.ReadSharedText(acfPath));
        if (depots is not { Count: > 0 }) return new(LocalPackageFailure.NotInstalled);

        // An unreadable config.vdf is a Steam problem, not "depot X has no key".
        if (SteamLibraryService.ReadSharedText(configVdfPath) is not { } config) return new(LocalPackageFailure.SteamNotFound);
        var keys = new Dictionary<long, string>();
        foreach (var pair in SteamConfigVdf.ExtractKeys(config))
            keys[pair.DepotId] = pair.Key;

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
        if (HasOtherBackup(appId, lua, destRoot)) return new(LocalPackageFailure.ExistingBackup);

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

    /// <summary>The SteamTools lua for these depots: the app, its installed DLCs, then each depot's key and pin.</summary>
    internal static string BuildLua(long appId, IReadOnlyList<InstalledDepot> depots, IReadOnlyDictionary<long, string> keys)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("-- Generated by LuaTools from this PC's Steam installation\n");
        sb.Append(inv, $"addappid({appId})\n");
        foreach (long dlc in depots.Select(static d => d.DlcAppId).OfType<long>().Where(d => d != appId).Distinct().Order())
            sb.Append(inv, $"addappid({dlc})\n");
        foreach (var d in depots.OrderBy(static d => d.DepotId))
        {
            sb.Append(inv, $"addappid({d.DepotId}, 1, \"{keys[d.DepotId]}\")\n");
            sb.Append(inv, $"setManifestid({d.DepotId}, \"{d.ManifestId}\", 0)\n");
        }
        return sb.ToString();
    }

    private static VdfNode? Child(VdfNode.Section section, string name) =>
        section.Children.FirstOrDefault(c => string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static long? ParseId(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id is > 0 and <= uint.MaxValue
            ? id : null;
}
