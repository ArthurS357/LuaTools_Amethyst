using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LuaToolsGui.Services.Backups;

/// <summary>One verified backup in <c>manifest-index.json</c>. Metadata only: there is no field a lua, a key or
/// a token could travel in, so the export cannot leak one whatever the vault holds.</summary>
public sealed record ManifestIndexEntry(
    long AppId,
    string? GameName,
    string Kind,
    int DepotCount,
    string ZipFileName,
    long ZipSizeBytes,
    string ZipSha256,
    DateTime UpdatedAtUtc);

/// <summary>On-disk shape of <c>manifest-index.json</c>, the portable catalog of a vault that another PC (or a
/// friend, through a synced folder) reads as a read-only custom source.</summary>
public sealed record ManifestIndexFile(int SchemaVersion, DateTime GeneratedAtUtc, IReadOnlyList<ManifestIndexEntry> Entries)
{
    public const int CurrentSchema = 1;
    public const string FileName = "manifest-index.json";
    public const string KindComplete = "complete";
    public const string KindLuaOnly = "lua-only";
}

/// <summary>What an index export wrote: games that verified, and games skipped because they did not.</summary>
public sealed record ManifestIndexExport(int Exported, int Refused);

/// <summary>Where a package found offline lives.</summary>
public enum LocalPackageOrigin
{
    LocalBackup,
    CustomSource,
}

/// <summary>A package the Add page can install without the network. <see cref="LuaOnly"/> is false when unknown
/// (a loose zip with no metadata); <see cref="KindKnown"/> is false exactly then, so nothing calls it complete.</summary>
public sealed record LocalPackageHit(long AppId, string Name, LocalPackageOrigin Origin, bool LuaOnly, bool KindKnown = true);

/// <summary>What a folder import did, per game.</summary>
public enum ManifestImportOutcome
{
    Imported,
    Promoted,
    Existing,
    Refused,
}

/// <summary>Totals of a folder import (the inline "X imported, Y promoted, Z existing, W refused").</summary>
public sealed record ManifestImportSummary(int Imported, int Promoted, int Existing, int Refused);

/// <summary>
/// Moving packages between vaults without any network: export a verified <c>manifest-index.json</c>, read another
/// vault (or a loose folder of zips) as a read-only custom source, and import a folder of packages into the vault.
/// </summary>
/// <remarks>
/// <para><b>Fail-closed.</b> Every zip that leaves a foreign folder is copied first and judged on the copy: the
/// SHA-256 the folder declares (manifest-index.json / metadata.json), the vault restore gate when metadata exists,
/// and the drop-zone screen (<see cref="LuaInstaller.DroppedZipProblem"/>). Any doubt refuses that package.</para>
/// <para><b>The custom source is never written.</b> Files there are only listed and copied out.</para>
/// </remarks>
public static class ManifestPackageExchange
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // ── Export ──────────────────────────────────────────────────────

    /// <summary>
    /// Verify every backup in <paramref name="destRoot"/> through the restore gate and write the ones that pass to
    /// <c>manifest-index.json</c> (atomic), sorted by appid. Hydrates every zip on a cloud folder: on demand only.
    /// </summary>
    /// <exception cref="IOException">The vault is a link or cannot be listed.</exception>
    public static ManifestIndexExport ExportIndex(string destRoot, CancellationToken ct = default)
    {
        if (ManifestBackupStore.IsLink(destRoot) || !Directory.Exists(destRoot))
            throw new IOException("The manifest backup folder is missing or is a link.");

        var entries = new List<ManifestIndexEntry>();
        int refused = 0;
        foreach (var dir in new DirectoryInfo(destRoot).EnumerateDirectories())
        {
            ct.ThrowIfCancellationRequested();
            if (ManifestBackupStore.TryParseAppDir(dir.Name) is not { } appId) continue;
            if (VerifiedEntry(dir.FullName, appId) is { } entry) entries.Add(entry);
            else refused++;
        }
        entries.Sort(static (a, b) => a.AppId.CompareTo(b.AppId));

        string path = Path.Combine(destRoot, ManifestIndexFile.FileName);
        if (ManifestBackupStore.IsLink(path)) throw new IOException("manifest-index.json is a link; refused");
        var file = new ManifestIndexFile(ManifestIndexFile.CurrentSchema, DateTime.UtcNow, entries);
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(file, Json), inPlaceFallback: false);
        return new ManifestIndexExport(entries.Count, refused);
    }

    /// <summary>
    /// Update one game's entry in an ALREADY-EXISTING <c>manifest-index.json</c> (metadata-only, zero zip reads).
    /// Never creates <c>manifest-index.json</c> when absent; rebuilds from metadata when an existing file is unreadable.
    /// </summary>
    internal static void UpsertExistingIndex(string destRoot, long appId)
    {
        string path = Path.Combine(destRoot, ManifestIndexFile.FileName);
        if (!File.Exists(path) && !Directory.Exists(path) && !ManifestBackupStore.IsLink(path)) return;
        if (ManifestBackupStore.IsLink(destRoot) || ManifestBackupStore.IsLink(path))
            throw new IOException("manifest-index.json is a link; refused");

        if (ReadIndex(destRoot) is not { } existing)
        {
            SyncExistingIndex(destRoot);
            return;
        }

        var updated = MetadataEntry(destRoot, appId);
        List<ManifestIndexEntry> next;
        if (updated is null)
        {
            if (!existing.ContainsKey(appId)) return;
            next = [.. existing.Values.Where(e => e.AppId != appId).OrderBy(static e => e.AppId)];
        }
        else
        {
            if (existing.TryGetValue(appId, out var current) && current == updated) return;
            next = [.. existing.Values.Where(e => e.AppId != appId).Append(updated).OrderBy(static e => e.AppId)];
        }

        var file = new ManifestIndexFile(ManifestIndexFile.CurrentSchema, DateTime.UtcNow, next);
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(file, Json), inPlaceFallback: false);
    }

    /// <summary>
    /// Re-sync an ALREADY-EXISTING <c>manifest-index.json</c> from per-game <c>metadata.json</c> + zip length only
    /// (zero zip bytes read; safe for batch passes on cloud folders). Never creates the file when absent.
    /// </summary>
    internal static void SyncExistingIndex(string destRoot)
    {
        string path = Path.Combine(destRoot, ManifestIndexFile.FileName);
        if (!File.Exists(path) && !Directory.Exists(path) && !ManifestBackupStore.IsLink(path)) return;
        if (ManifestBackupStore.IsLink(destRoot) || ManifestBackupStore.IsLink(path))
            throw new IOException("manifest-index.json is a link; refused");

        var entries = new List<ManifestIndexEntry>();
        foreach (var dir in new DirectoryInfo(destRoot).EnumerateDirectories())
        {
            if (ManifestBackupStore.TryParseAppDir(dir.Name) is not { } appId) continue;
            if (MetadataEntry(destRoot, appId) is { } entry) entries.Add(entry);
        }
        entries.Sort(static (a, b) => a.AppId.CompareTo(b.AppId));

        if (ReadIndex(destRoot) is { } existing
            && existing.Values.OrderBy(static e => e.AppId).SequenceEqual(entries))
            return;

        var file = new ManifestIndexFile(ManifestIndexFile.CurrentSchema, DateTime.UtcNow, entries);
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(file, Json), inPlaceFallback: false);
    }

    private static ManifestIndexEntry? MetadataEntry(string destRoot, long appId)
    {
        string appDir = Path.Combine(destRoot, appId.ToString(CultureInfo.InvariantCulture));
        string zip = ManifestBackupStore.ZipPath(appDir, appId);
        if (ManifestBackupStore.IsLink(appDir) || ManifestBackupStore.IsLink(zip) || !File.Exists(zip))
            return null;
        if (ManifestBackupStore.ReadMetadata(appDir, appId) is not { } meta || !IsSha256(meta.ZipSha256))
            return null;
        if (meta.ZipSizeBytes is not null && !ManifestBackupStore.HasExpectedZip(zip, meta))
            return null;

        long size;
        if (meta.ZipSizeBytes is { } recordedSize)
        {
            size = recordedSize;
        }
        else
        {
            try { size = new FileInfo(zip).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
        if (size < 0) return null;

        return new ManifestIndexEntry(appId, meta.Name,
            meta.Manifests.Count > 0 ? ManifestIndexFile.KindComplete : ManifestIndexFile.KindLuaOnly,
            meta.Manifests.Select(static m => m.DepotId).Distinct().Count(),
            VaultZipName(appId), size, meta.ZipSha256, meta.UpdatedAtUtc);
    }

    private static ManifestIndexEntry? VerifiedEntry(string appDir, long appId)
    {
        string zip = ManifestBackupStore.ZipPath(appDir, appId);
        if (ManifestBackupStore.IsLink(appDir) || ManifestBackupStore.IsLink(zip) || !File.Exists(zip)
            || ManifestBackupStore.ReadMetadata(appDir, appId) is not { } meta)
            return null;
        try
        {
            using var fs = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (ManifestBackupStore.ArchiveProblem(fs, appId, meta) is not null) return null;
            return new ManifestIndexEntry(appId, meta.Name,
                meta.Manifests.Count > 0 ? ManifestIndexFile.KindComplete : ManifestIndexFile.KindLuaOnly,
                meta.Manifests.Select(static m => m.DepotId).Distinct().Count(),
                VaultZipName(appId), fs.Length, meta.ZipSha256, meta.UpdatedAtUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The <c>manifest-index.json</c> at <paramref name="root"/>, by appid, or null when absent or not trustworthy as
    /// a whole (wrong schema, a malformed entry, a duplicate, a zip name that is not one of the two canonical forms).
    /// </summary>
    public static IReadOnlyDictionary<long, ManifestIndexEntry>? ReadIndex(string root)
    {
        try
        {
            string path = Path.Combine(root, ManifestIndexFile.FileName);
            if (ManifestBackupStore.IsLink(root) || ManifestBackupStore.IsLink(path) || !File.Exists(path)) return null;
            var file = JsonSerializer.Deserialize<ManifestIndexFile>(File.ReadAllBytes(path), Json);
            if (file is not { SchemaVersion: ManifestIndexFile.CurrentSchema, Entries: not null }) return null;

            var byId = new Dictionary<long, ManifestIndexEntry>();
            foreach (var e in file.Entries)
            {
                if (e is null || e.AppId is <= 0 or > uint.MaxValue || !IsSha256(e.ZipSha256)
                    || e.Kind is not (ManifestIndexFile.KindComplete or ManifestIndexFile.KindLuaOnly)
                    || e.DepotCount < 0 || e.ZipSizeBytes < 0
                    || (e.ZipFileName != VaultZipName(e.AppId) && e.ZipFileName != FlatZipName(e.AppId))
                    || !byId.TryAdd(e.AppId, e))
                    return null;
            }
            return byId;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool IsSha256(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);

    private static string VaultZipName(long appId) =>
        $"{appId.ToString(CultureInfo.InvariantCulture)}/{appId.ToString(CultureInfo.InvariantCulture)}.zip";

    private static string FlatZipName(long appId) => $"{appId.ToString(CultureInfo.InvariantCulture)}.zip";

    // ── Offline catalog (Add page) ─────────────────────────────────

    /// <summary>The games the local vault holds (index.json, or the per-game metadata; zero zip bytes read).</summary>
    public static IEnumerable<LocalPackageHit> ListLocalBackup(string vault, Func<long, string?> nameOf) =>
        ManifestBackupStore.LoadOrScanIndex(vault).Games.Select(g => new LocalPackageHit(
            g.AppId, g.Name ?? nameOf(g.AppId) ?? g.AppId.ToString(CultureInfo.InvariantCulture),
            LocalPackageOrigin.LocalBackup, !g.HasManifests));

    /// <summary>
    /// The games a read-only custom source offers: its <c>manifest-index.json</c> when valid; otherwise every
    /// <c>&lt;appid&gt;\metadata.json</c> (a shared vault) plus every loose <c>&lt;appid&gt;.zip</c>. Nothing is written.
    /// </summary>
    public static IEnumerable<LocalPackageHit> ListCustomSource(string root, Func<long, string?> nameOf)
    {
        if (ManifestBackupStore.IsLink(root) || !Directory.Exists(root)) return [];
        string indexPath = Path.Combine(root, ManifestIndexFile.FileName);
        bool indexPresent = File.Exists(indexPath) || Directory.Exists(indexPath) || ManifestBackupStore.IsLink(indexPath);
        if (ReadIndex(root) is { } index)
            return index.Values.OrderBy(static e => e.AppId).Select(e => new LocalPackageHit(
                e.AppId, e.GameName ?? nameOf(e.AppId) ?? e.AppId.ToString(CultureInfo.InvariantCulture),
                LocalPackageOrigin.CustomSource, e.Kind == ManifestIndexFile.KindLuaOnly));
        if (indexPresent) return [];

        var hits = ManifestBackupStore.ScanIndex(root).Games.Select(g => new LocalPackageHit(
            g.AppId, g.Name ?? nameOf(g.AppId) ?? g.AppId.ToString(CultureInfo.InvariantCulture),
            LocalPackageOrigin.CustomSource, !g.HasManifests)).ToList();
        var seen = hits.Select(static h => h.AppId).ToHashSet();
        foreach (var zip in new DirectoryInfo(root).EnumerateFiles("*.zip"))
        {
            if (ManifestBackupStore.IsLink(zip.FullName)) continue;
            if (ManifestBackupStore.TryParseAppDir(Path.GetFileNameWithoutExtension(zip.Name)) is { } id && seen.Add(id))
                hits.Add(new LocalPackageHit(id, nameOf(id) ?? id.ToString(CultureInfo.InvariantCulture),
                    LocalPackageOrigin.CustomSource, LuaOnly: false, KindKnown: false));
        }
        return hits;
    }

    /// <summary>Name contains the query, or the appid equals it. Local backup first, then by name; at most
    /// <paramref name="max"/>.</summary>
    public static IReadOnlyList<LocalPackageHit> Search(IEnumerable<LocalPackageHit> all, string query, int max = 20)
    {
        string q = query.Trim();
        if (q.Length == 0) return [];
        return [.. all.Where(h => h.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                  || h.AppId.ToString(CultureInfo.InvariantCulture) == q)
            .OrderBy(static h => h.Origin).ThenBy(static h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max)];
    }

    /// <summary>
    /// Copy a custom-source package to <paramref name="stagingDir"/> and check THE COPY, held through a pin until the
    /// install has read it: the SHA-256 manifest-index.json declares, the vault restore gate when the source has a
    /// metadata.json for it, and the drop-zone screen. Null (and the copy deleted) when any check fails.
    /// </summary>
    public static (string Path, FileStream Pin)? StageCustomSource(long appId, string root, string stagingDir)
    {
        if (appId is <= 0 or > uint.MaxValue || ManifestBackupStore.IsLink(root)) return null;
        var index = ReadIndex(root);
        string indexPath = Path.Combine(root, ManifestIndexFile.FileName);
        if ((File.Exists(indexPath) || Directory.Exists(indexPath) || ManifestBackupStore.IsLink(indexPath)) && index is null)
            return null; // unreadable or untrusted index
        ManifestIndexEntry? entry = null;
        if (index is not null && !index.TryGetValue(appId, out entry)) return null;

        string id = appId.ToString(CultureInfo.InvariantCulture);
        string appDir = Path.Combine(root, id);
        string vaultZip = ManifestBackupStore.ZipPath(appDir, appId);
        bool vaultLayout = entry?.ZipFileName == VaultZipName(appId) || (entry is null && File.Exists(vaultZip));
        string zip = vaultLayout ? vaultZip : Path.Combine(root, FlatZipName(appId));
        if ((vaultLayout && ManifestBackupStore.IsLink(appDir)) || ManifestBackupStore.IsLink(zip) || !File.Exists(zip)) return null;

        // A shared vault's game folder must carry usable metadata: one that is missing or damaged is refused, not
        // treated as a loose zip with nothing to check against.
        ManifestBackupMetadata? meta = vaultLayout ? ManifestBackupStore.ReadMetadata(appDir, appId) : null;
        if (vaultLayout && meta is null) return null;

        Directory.CreateDirectory(stagingDir);
        string staged = Path.Combine(stagingDir, $"luatools_source_{Guid.NewGuid():N}_{id}.zip");
        FileStream? pin = null;
        try
        {
            File.Copy(zip, staged);
            pin = AssetIntegrity.OpenPinned(staged);
            if (PackageProblem(pin, staged, appId, meta, entry?.ZipSha256) is null) return (staged, pin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* unverifiable = refused */ }

        pin?.Dispose();
        try { File.Delete(staged); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* temp */ }
        return null;
    }

    /// <summary>Why a staged foreign package must not be used, or null. <paramref name="zip"/> is the pinned copy.</summary>
    internal static string? PackageProblem(Stream zip, string stagedPath, long appId, ManifestBackupMetadata? meta, string? expectedSha)
    {
        if (expectedSha is not null)
        {
            zip.Position = 0;
            string sha = Convert.ToHexStringLower(SHA256.HashData(zip));
            zip.Position = 0;
            if (!string.Equals(sha, expectedSha, StringComparison.OrdinalIgnoreCase))
                return "the zip does not match the SHA-256 in manifest-index.json";
        }
        if (meta is not null && ManifestBackupStore.ArchiveProblem(zip, appId, meta) is { } problem) return problem;
        return LuaInstaller.DroppedZipProblem(stagedPath);
    }

    // ── Folder import ───────────────────────────────────────────────

    /// <summary>
    /// Import every package in <paramref name="sourceDir"/> (loose <c>*.zip</c> and shared-vault <c>&lt;appid&gt;\&lt;appid&gt;.zip</c>)
    /// into <paramref name="destRoot"/>. New games are added, a lua-only backup is promoted when the package brings
    /// manifests its lua declares, and a backup with manifests is never replaced. The source folder is only read.
    /// </summary>
    /// <exception cref="ArgumentException">The source is the vault itself (or inside / around it), or the vault is
    /// not an acceptable destination.</exception>
    public static ManifestImportSummary ImportFolder(
        string sourceDir, string destRoot, Func<long, string?> nameOf, IProgress<(int Done, int Total)>? progress,
        CancellationToken ct)
    {
        if (Overlaps(sourceDir, destRoot)) throw new ArgumentException("The import folder overlaps the backup folder.", nameof(sourceDir));
        if (ManifestBackupStore.IsLink(sourceDir) || !Directory.Exists(sourceDir))
            throw new IOException("The import folder is missing or is a link.");

        string indexPath = Path.Combine(sourceDir, ManifestIndexFile.FileName);
        bool indexPresent = File.Exists(indexPath) || Directory.Exists(indexPath) || ManifestBackupStore.IsLink(indexPath);
        var index = ReadIndex(sourceDir);
        var candidates = Candidates(sourceDir);
        if (indexPresent && index is null)
        {
            AppLog.Log("manifest backup: import refused: manifest-index.json is present but unreadable or untrusted");
            progress?.Report((candidates.Count, candidates.Count));
            return new ManifestImportSummary(0, 0, 0, candidates.Count);
        }
        int imported = 0, promoted = 0, existing = 0, refused = 0;
        progress?.Report((0, candidates.Count));
        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (zip, appId, metaDir) = candidates[i];
            var entry = appId is { } id && index is not null ? index.GetValueOrDefault(id) : null;
            var outcome = appId is { } known ? ImportOne(zip, known, metaDir, entry, index is not null, destRoot, nameOf)
                : ManifestImportOutcome.Refused;
            AppLog.Log($"manifest backup: import {Path.GetFileName(zip)}: {outcome}");
            switch (outcome)
            {
                case ManifestImportOutcome.Imported: imported++; break;
                case ManifestImportOutcome.Promoted: promoted++; break;
                case ManifestImportOutcome.Existing: existing++; break;
                default: refused++; break;
            }
            progress?.Report((i + 1, candidates.Count));
        }
        return new ManifestImportSummary(imported, promoted, existing, refused);
    }

    /// <summary>True when either folder is the other or contains it: importing a vault into itself loops.</summary>
    public static bool Overlaps(string a, string b)
    {
        try
        {
            string x = Path.GetFullPath(a).TrimEnd('\\', '/') + "\\", y = Path.GetFullPath(b).TrimEnd('\\', '/') + "\\";
            return x.StartsWith(y, StringComparison.OrdinalIgnoreCase) || y.StartsWith(x, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return true; }
    }

    /// <summary>(zip, appid or null when it names none, the folder holding its metadata.json or null).</summary>
    private static List<(string Zip, long? AppId, string? MetaDir)> Candidates(string sourceDir)
    {
        var found = new List<(string, long?, string?)>();
        var root = new DirectoryInfo(sourceDir);
        foreach (var f in root.EnumerateFiles("*.zip").OrderBy(static f => f.Name, StringComparer.Ordinal))
            found.Add((f.FullName, ManifestBackupStore.IsLink(f.FullName) ? null : LuaInstaller.AppIdForZip(f.FullName), null));
        foreach (var d in root.EnumerateDirectories().OrderBy(static d => d.Name, StringComparer.Ordinal))
        {
            if (ManifestBackupStore.TryParseAppDir(d.Name) is not { } id || ManifestBackupStore.IsLink(d.FullName)) continue;
            string zip = ManifestBackupStore.ZipPath(d.FullName, id);
            if (File.Exists(zip)) found.Add((zip, id, d.FullName));
        }
        return found;
    }

    private static ManifestImportOutcome ImportOne(
        string zip, long appId, string? metaDir, ManifestIndexEntry? entry, bool hasIndex, string destRoot,
        Func<long, string?> nameOf)
    {
        // A folder that ships an index vouches for every package (and layout) in it; a shared vault folder must carry metadata.json.
        string expectedZipName = metaDir is not null ? VaultZipName(appId) : FlatZipName(appId);
        if (ManifestBackupStore.IsLink(zip) || (hasIndex && (entry is null || entry.ZipFileName != expectedZipName)))
            return ManifestImportOutcome.Refused;
        ManifestBackupMetadata? meta = metaDir is not null ? ManifestBackupStore.ReadMetadata(metaDir, appId) : null;
        if (metaDir is not null && meta is null)
            return ManifestImportOutcome.Refused; // missing or damaged metadata.json: nothing to verify against

        string work = Path.Combine(Path.GetTempPath(), $"luatools_import_{Guid.NewGuid():N}");
        try
        {
            string staged = Path.Combine(work, "package.zip");
            string depotCache = Path.Combine(work, "depotcache");
            Directory.CreateDirectory(depotCache);
            File.Copy(zip, staged);
            using var fs = AssetIntegrity.OpenPinned(staged);
            if (PackageProblem(fs, staged, appId, meta, entry?.ZipSha256) is { } problem)
            {
                AppLog.Log($"manifest backup: import of {appId} refused: {problem}");
                return ManifestImportOutcome.Refused;
            }

            if (Unpack(fs, appId, depotCache) is not { } lua) return ManifestImportOutcome.Refused;
            string appDir = Path.Combine(destRoot, appId.ToString(CultureInfo.InvariantCulture));
            var stored = ManifestBackupStore.ReadMetadata(appDir, appId);
            bool anyStored = File.Exists(ManifestBackupStore.ZipPath(appDir, appId))
                             || File.Exists(Path.Combine(appDir, ManifestBackupStore.MetadataFileName));
            // Kept as is: a backup with manifests, an unreadable one, or a lua-only one this package cannot complete.
            if (anyStored && (stored is null || stored.EffectiveHasManifests || !BringsManifests(lua, appId, depotCache)))
                return ManifestImportOutcome.Existing;

            string? name = nameOf(appId) ?? meta?.Name ?? entry?.GameName;
            var outcome = ManifestBackupStore.BackupGenerated(
                appId, lua, new Dictionary<long, string>(), depotCache, destRoot, name);
            if (outcome.Failed)
            {
                AppLog.Log($"manifest backup: import of {appId} not written: {outcome.Error}");
                return ManifestImportOutcome.Refused;
            }
            return stored is null ? ManifestImportOutcome.Imported : ManifestImportOutcome.Promoted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Log($"manifest backup: import of {appId} failed: {ex.GetType().Name}");
            return ManifestImportOutcome.Refused;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* temp, swept by the OS */ }
        }
    }

    /// <summary>The package's lua bytes, with its well-named manifests written to <paramref name="depotCache"/>
    /// (bounded reads). Null when it holds no lua for this game.</summary>
    private static byte[]? Unpack(Stream zip, long appId, string depotCache)
    {
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (LuaInstaller.SelectLuaEntry(archive, appId) is not { } luaEntry
            || ManifestBackupStore.ReadEntry(luaEntry, ManifestBackupPolicy.MaxLuaBytes) is not { } lua)
            return null;
        foreach (var e in archive.Entries)
        {
            if (!LuaInstaller.ManifestNameRegex().IsMatch(e.Name)) continue;
            if (ManifestBackupStore.ReadEntry(e, ManifestFile.MaxManifestBytes) is { } bytes)
                File.WriteAllBytes(Path.Combine(depotCache, e.Name), bytes);
        }
        return lua;
    }

    /// <summary>Whether the package holds at least one whole manifest for a depot its lua declares: only then does
    /// it turn a lua-only backup into a complete one.</summary>
    private static bool BringsManifests(byte[] luaBytes, long appId, string depotCache)
    {
        var lua = LuaFileParser.ParseText(ManifestBackupStore.DecodeText(luaBytes), appId);
        var declared = lua.Entries.Select(static e => e.Id).Concat(lua.ActivePins.Keys).Concat(lua.CommentedPins.Keys).ToHashSet();
        return new DirectoryInfo(depotCache).EnumerateFiles("*.manifest").Any(f =>
            ManifestBackupPolicy.TryParseManifestName(f.Name, out long depot, out string id)
            && declared.Contains(depot) && ManifestFile.IsIntact(f.FullName, depot, id));
    }
}
