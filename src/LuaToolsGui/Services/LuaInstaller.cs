using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>Thrown when a lua is refused because its contents don't belong in a Steam manifest. Distinct
/// from an IO failure so callers can tell "we blocked this" from "the disk was busy".</summary>
public sealed class LuaValidationException(string message) : Exception(message);

/// <summary>Outcome of installing a downloaded artifact into Steam.</summary>
public record InstallResult(bool LuaInstalled, int ManifestCount, IReadOnlyList<string> Failed, string? Error)
{
    public bool AnyFailed => Failed.Count > 0 || Error is not null;
    public static InstallResult Fail(string error) => new(false, 0, [], error);
}

/// <summary>
/// Installs downloaded lua/manifest files into Steam: &lt;appid&gt;.lua → config\stplug-in,
/// *.manifest → depotcache. Best-effort per file (a locked file doesn't abort the rest).
///
/// Note the asymmetry, it is not a typo: stplug-in is under config (it is SteamTools'), depotcache is
/// NOT (it is Steam's own, a sibling of steamapps). See <c>SteamService.DepotCacheDir</c> — writing
/// manifests under config was a real bug that silently broke every pinned download.
///
/// When the "Auto Update Apps" setting is on (default), setManifestid() lines in the lua are
/// commented out so the app isn't pinned to a version and Steam keeps it updated. When off, the
/// lua is installed as-is (manifest pins intact). Manifest files are copied either way.
/// </summary>
public partial class LuaInstaller(SteamService steam, SettingsService settings, CacheService cache, LuaVault vault)
{
    private bool AutoUpdate => settings.AutoUpdateApps;

    // F-07a: every caller (queue, drag-and-drop, Fixes, HTTP bridge) writes the same stplug-in/depotcache.
    // The installs are synchronous, so nothing ever awaits while holding this.
    private readonly Lock _installLock = new();

    /// <summary>Raised (with the appid) whenever a lua is successfully installed — via any path (plugin,
    /// drag-drop, Add page, Fixes). The UI subscribes to refresh the library live. May fire on a
    /// background thread, so handlers must marshal to the UI thread.</summary>
    public event Action<long>? Installed;

    /// <summary>Raised (with the appid) after a lua is deleted outside the app's own pages (the store-page
    /// bridge's /remove), so Home and Manage drop the game. May fire on a background thread.</summary>
    public event Action<long>? Removed;

    internal void NotifyRemoved(long appId)
    {
        AppLog.Log($"remove: {appId}.lua removed");
        try { Removed?.Invoke(appId); }
        catch (Exception ex) { AppLog.Log($"remove: a Removed subscriber threw: {ex.GetType().Name}: {ex.Message}"); /* the file is already gone */ }
    }

    /// <summary>
    /// Block until no install is in flight. <see cref="Installed"/> fires mid-<see cref="InstallZip"/> (right
    /// after the lua, before the remaining manifests are extracted), so a subscriber that reads the result —
    /// the manifest backup — calls this from its own thread first to see the finished install.
    /// </summary>
    /// <summary>True while any install (queue, drag-drop, Add page, Fixes, plugin, restore) holds the install lock.
    /// Game cleanup refuses then, so it never deletes a lua or manifest an install is writing.</summary>
    public bool IsInstalling
    {
        get
        {
            if (!_installLock.TryEnter()) return true;
            _installLock.Exit();
            return false;
        }
    }

    public void WaitForInstallsToSettle(CancellationToken ct = default)
    {
        while (!_installLock.TryEnter(50))
            ct.ThrowIfCancellationRequested();
        _installLock.Exit();
    }

    // "386940_18234567.lua" → "18234567". A plain "386940.lua" has no build id → null.
    [GeneratedRegex(@"^\s*\d+_(\d+)\s*$")]
    private static partial Regex BuildIdRegex();

    /// <summary>
    /// The Steam build id a lua file name declares (&lt;appid&gt;_&lt;buildid&gt;.lua), or null for a plain
    /// &lt;appid&gt;.lua. This is the ONLY place build identity comes from — the file name, whether that's a
    /// staged download (which keeps the server's Content-Disposition name) or an entry inside a zip.
    /// </summary>
    public static string? BuildIdFromFileName(string path)
    {
        var m = BuildIdRegex().Match(Path.GetFileNameWithoutExtension(path));
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// A lua named &lt;appid&gt;_&lt;buildid&gt;.lua must keep its manifest pins, even with "Auto Update Apps"
    /// on. Those pins ARE the build — installing it de-pinned would hand the user whatever version Steam
    /// ships today while calling it the build they picked. Same reasoning as a Denuvo fix's forceLocked.
    /// </summary>
    private static bool KeepPinsFor(string? buildId, bool forceLocked) => forceLocked || buildId is not null;

    /// <summary>
    /// Store what was just written to stplug-in. Called with the INSTALLED file (not the staged source) so
    /// the stored bytes are exactly what Steam reads — which is what makes this variant resolve as the
    /// active one.
    ///
    /// <para>
    /// A build lua (<c>&lt;appid&gt;_&lt;buildid&gt;.lua</c>) is captured as its own variant — those
    /// accumulate, that's the point of the switcher. A plain lua instead re-points the single Default slot
    /// via <see cref="LuaVault.SyncDefaultFromLive"/>: capturing it would append a second "default" row
    /// every time a game was re-added from a different generator, which is exactly the bug this replaced.
    /// </para>
    /// </summary>
    private void CaptureInstalled(long appId, string installedPath, string? buildId, string? source)
    {
        try
        {
            if (buildId is not null)
                vault.Capture(appId, installedPath, LuaVariantKind.Build, buildId, source);
            else
                vault.SyncDefaultFromLive(appId);
        }
        catch (Exception ex) { AppLog.Log($"install: lua vault capture failed (install continues): {ex.GetType().Name}: {ex.Message}"); /* the vault is a convenience — a hiccup here must never fail an install */ }
    }

    /// <summary>Record a just-installed appid in the "recently added" list (cache.json's LoadedAppIds), so
    /// the store-page plugin can surface it in the "games added since last Steam restart" popup. Best-effort
    /// — a caching hiccup must never fail an install. Also fires <see cref="Installed"/> so the app's own
    /// Home/Manage library views refresh (this is the single chokepoint every lua install passes through).</summary>
    private void RecordLoaded(long appId)
    {
        AppLog.Log($"install: {appId}.lua installed");
        try { cache.SaveLoadedAppIds(cache.GetLoadedAppIds().Append(appId)); }
        catch (Exception ex) { AppLog.Log($"install: could not record the loaded app id: {ex.GetType().Name}: {ex.Message}"); /* the notification is cosmetic */ }
        try { Installed?.Invoke(appId); }
        catch (Exception ex) { AppLog.Log($"install: an Installed subscriber threw: {ex.GetType().Name}: {ex.Message}"); /* a subscriber blowing up must never fail an install */ }
    }

    // setManifestid(depot, "manifestid", ...) — pins a depot to a fixed version. Commenting it out
    // (and skipping the .manifest) lets Steam fetch the latest, so the app auto-updates.
    [GeneratedRegex(@"^(\s*)(setManifestid\s*\()", RegexOptions.IgnoreCase)]
    private static partial Regex SetManifestLineRegex();

    /// <summary>Comment out every (uncommented) setManifestid line so the app isn't version-pinned.</summary>
    private static string CommentOutManifestPins(string lua)
    {
        var lines = lua.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("--")) continue; // already commented
            // Preserve the original leading whitespace, insert "-- " before setManifestid.
            lines[i] = SetManifestLineRegex().Replace(lines[i], "$1-- $2");
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Write a lua to <paramref name="dest"/>. Comments out manifest pins when AutoUpdate is on, UNLESS
    /// <paramref name="forceLocked"/> is set (Denuvo fixes must stay version-pinned → keep setManifestid).
    /// </summary>
    private void WriteLua(string sourceLuaPath, string dest, bool forceLocked = false)
    {
        // Screen BEFORE writing, and before any rewrite, so what's judged is what the source actually said.
        // This is the single chokepoint every install path funnels through (InstallLua and InstallZip), so
        // one check here covers the plugin, drag-and-drop, the Add page and Fixes.
        string lua = File.ReadAllText(sourceLuaPath);
        var screen = LuaManifestValidator.Screen(lua);
        if (screen.Rejected)
            throw new LuaValidationException(
                $"Refused to install {Path.GetFileName(dest)}: the lua {screen.Reason}.");

        if (screen.UnrecognizedLines > 0)
            AppLog.Log(
                $"lua screen: {Path.GetFileName(dest)} has {screen.UnrecognizedLines} unrecognized line(s) " +
                "— installed anyway (not a known manifest directive, or an addappid key the engine drops)");

        if (AutoUpdate && !forceLocked)
            AtomicFile.WriteAllText(dest, CommentOutManifestPins(lua));
        else
            AtomicFile.Write(dest, p => File.Copy(sourceLuaPath, p, overwrite: true));

        StampNow(dest);
    }

    /// <summary>Appids with a lua in stplug-in (a directory listing, no file read). Call off the UI thread.</summary>
    public HashSet<long> InstalledAppIds() =>
        steam.StPlugInDir is { } dir ? [.. EnumerateInstalled(dir).Select(static e => e.AppId)] : [];

    /// <summary>Path of the already-installed &lt;appid&gt;.lua in stplug-in, or null.</summary>
    public string? ReadInstalledLua(long appId)
    {
        string? dir = steam.StPlugInDir;
        if (dir is null) return null;
        string path = Path.Combine(dir, $"{appId}.lua");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Copy a bare &lt;appid&gt;.lua into stplug-in (overwrites). Used for DLC unlocks.
    /// <paramref name="forceLocked"/> keeps manifest pins (for Denuvo fixes). The build id is read from
    /// <paramref name="luaPath"/>'s own name, so a &lt;appid&gt;_&lt;buildid&gt;.lua is vaulted as that build.</summary>
    public InstallResult InstallLua(string luaPath, long appId, bool forceLocked = false, string? source = null)
    {
        lock (_installLock) return InstallLuaLocked(luaPath, appId, forceLocked, source);
    }

    private InstallResult InstallLuaLocked(string luaPath, long appId, bool forceLocked, string? source)
    {
        string? dir = steam.StPlugInDir;
        if (dir is null) return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);

        try
        {
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, $"{appId}.lua");
            string? buildId = BuildIdFromFileName(luaPath);

            WriteLua(luaPath, dest, KeepPinsFor(buildId, forceLocked));
            CaptureInstalled(appId, dest, buildId, source); // exactly what Steam now reads → the active build
            RecordLoaded(appId);
            return new InstallResult(LuaInstalled: true, ManifestCount: 0, Failed: [], Error: null);
        }
        catch (Exception ex)
        {
            return InstallResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Preserve the original manifest write timestamp carried by a zip entry (within DOS 2-second granularity)
    /// so restoring an older backup zip does not make an outdated manifest look newer than a later Steam patch.
    /// An uninitialized DOS epoch entry is stamped now (extraction already copied 1980 onto the file, which
    /// would rank it oldest), and future timestamps are clamped to now. Best-effort.
    /// </summary>
    internal static void PreserveManifestLastWriteTime(string path, DateTimeOffset entryLastWrite)
    {
        try
        {
            DateTime utc = entryLastWrite.UtcDateTime;
            if (utc <= new DateTime(1980, 1, 2, 0, 0, 0, DateTimeKind.Utc))
            {
                StampNow(path);
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            if (utc > nowUtc) utc = nowUtc;
            File.SetLastWriteTimeUtc(path, utc);
        }
        catch (Exception ex) { AppLog.Log($"install: could not restore manifest timestamp: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>
    /// Stamp a freshly-installed file's timestamps to "now". File.Copy/extract carries the source's
    /// timestamps (and NTFS tunneling can preserve an old CreationTime when overwriting), so without
    /// this a just-added lua can show a months-old "Added" date. Best-effort.
    /// </summary>
    private static void StampNow(string path)
    {
        try
        {
            var now = DateTime.Now;
            File.SetCreationTime(path, now);
            File.SetLastWriteTime(path, now);
        }
        catch (Exception ex) { AppLog.Log($"install: could not stamp the file time: {ex.GetType().Name}: {ex.Message}"); /* timestamp is cosmetic — never fail an install over it */ }
    }

    /// <summary>
    /// Every installed game lua in stplug-in, as (appid, full path). Skips non-numeric names
    /// (Steamtools.lua etc.). Shared by the Manage and Builds pages so the scan rule lives in one place.
    /// </summary>
    public static IEnumerable<(long AppId, string Path)> EnumerateInstalled(string stPlugInDir)
    {
        // A folder that vanishes between Exists and the listing (Steam moved or reinstalled, a test tearing down)
        // is the same as an empty one. It used to throw out of the async void page loads and end the process.
        string[] files;
        try { files = Directory.Exists(stPlugInDir) ? Directory.GetFiles(stPlugInDir, "*.lua") : []; }
        catch (DirectoryNotFoundException) { files = []; }
        foreach (string path in files)
            if (long.TryParse(Path.GetFileNameWithoutExtension(path), out long appId))
                yield return (appId, path);
    }

    /// <summary>True if the path is a file type we know how to install (.lua, .manifest, .zip).</summary>
    public static bool IsInstallable(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".lua", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".manifest", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    // F-07b: same shape rule as ManifestNameRegex ([0-9], \z). Anything else — "1234_abc.lua",
    // "3768760 (1).lua", "1234_567.manifest" — is refused rather than guessed at.
    [GeneratedRegex(@"^([0-9]+)(?:_[0-9]+)?\.(?:lua|zip)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppIdNameRegex();

    /// <summary>
    /// The appid a .lua/.zip represents: <c>&lt;appid&gt;.lua</c> or <c>&lt;appid&gt;_&lt;buildid&gt;.lua</c>
    /// (same for .zip). Null for any other name or an appid outside Steam's uint32 range.
    /// </summary>
    public static long? AppIdFromFileName(string path)
    {
        var m = AppIdNameRegex().Match(Path.GetFileName(path));
        return m.Success && long.TryParse(m.Groups[1].Value, out long id) && id is > 0 and <= uint.MaxValue
            ? id : null;
    }

    /// <summary>
    /// The one .lua entry a zip installs for <paramref name="appId"/>. Shared by <see cref="InstallZip"/> and
    /// <see cref="ParseZipLua"/> so the overwrite diff shows exactly what gets written (F-07b). Only canonical
    /// names for this appid count; several → highest build id (a plain &lt;appid&gt;.lua ranks lowest),
    /// ties by ordinal FullName. Null when none qualifies.
    /// </summary>
    internal static ZipArchiveEntry? SelectLuaEntry(ZipArchive archive, long appId) =>
        archive.Entries
            .Where(e => e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) && AppIdFromFileName(e.Name) == appId)
            .OrderByDescending(e => long.TryParse(BuildIdFromFileName(e.Name), out long b) ? b : -1)
            .ThenBy(e => e.FullName, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>Parse the lua <see cref="InstallZip"/> would install from this zip, without installing it.
    /// Null if the zip can't be read or has no qualifying lua.</summary>
    public static LuaContents? ParseZipLua(string zipPath, long appId)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            if (SelectLuaEntry(archive, appId) is not { } luaEntry) return null;

            string tmp = Path.Combine(Path.GetTempPath(), $"luatools_diff_{appId}_{Guid.NewGuid():N}.lua");
            luaEntry.ExtractToFile(tmp, overwrite: true);
            try { return LuaFileParser.Parse(tmp, appId); }
            finally { try { File.Delete(tmp); } catch { /* temp cleanup best-effort */ } }
        }
        catch { return null; }
    }

    /// <summary>
    /// Why a zip the USER handed in (drag-and-drop, Ctrl+V, Browse) must not be installed, or null. Packages shared on
    /// Discord often wrap their files in one folder and add a readme; <see cref="InstallZip"/> already flattens by entry
    /// name and skips text files, so both are fine. What is refused outright: anything <see cref="FixAnalyzer"/> blocks
    /// (rooted or escaping paths, bombs, a hostile lua), executable content, and symlink entries — a manifest package
    /// never carries either. NOT applied to Fixes, whose zips are executables by nature.
    /// </summary>
    public static string? DroppedZipProblem(string zipPath)
    {
        // A throwaway root: only GetFullPath runs on it (no disk access), and it turns on the zip-slip and
        // duplicate-destination checks that a null root would skip.
        var analysis = FixAnalyzer.AnalyzeArchive(zipPath, Path.Combine(Path.GetTempPath(), "luatools_drop_screen"));
        if (analysis.Blocked) return analysis.BlockReason;
        if (analysis.Findings.FirstOrDefault(static f => f.Kind == FixFindingKind.ExecutableContent) is { } exe)
            return exe.ToString();

        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            const int UnixTypeMask = 0xF000, UnixSymlink = 0xA000;
            var link = archive.Entries.FirstOrDefault(static e => ((e.ExternalAttributes >> 16) & UnixTypeMask) == UnixSymlink);
            return link is null ? null : $"{link.FullName}: symlink entry";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "the archive could not be read";
        }
    }

    /// <summary>
    /// Resolve the appid for a dropped .zip: the zip's own filename if numeric, else the numeric name
    /// of the .lua entry inside it (e.g. a zip containing 480.lua). Null if neither yields an appid.
    /// </summary>
    public static long? AppIdForZip(string zipPath)
    {
        if (AppIdFromFileName(zipPath) is { } fromName) return fromName;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
                // AppIdFromFileName rather than a whole-name parse, so a build-named entry like
                // "386940_18234567.lua" still resolves to 386940.
                if (entry.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) &&
                    AppIdFromFileName(entry.Name) is { } id)
                    return id;
        }
        catch { /* unreadable zip — caller handles null */ }
        return null;
    }

    /// <summary>
    /// Install a loose .lua file by its filename appid (&lt;appid&gt;.lua → stplug-in). The .lua at
    /// <paramref name="luaPath"/> may have any name; it's copied as &lt;appid&gt;.lua.
    /// </summary>
    public InstallResult InstallLuaFile(string luaPath, long appId, bool forceLocked = false, string? source = null) =>
        InstallLua(luaPath, appId, forceLocked, source);

    // F-03: the only manifest name InstallZip will write. [0-9] and \z, not \d and $: Unicode digits and a
    // trailing newline would otherwise slip through.
    [GeneratedRegex(@"^[0-9]+_[0-9]+\.manifest\z", RegexOptions.CultureInvariant)]
    internal static partial Regex ManifestNameRegex();

    /// <summary>Copy a loose .manifest into depotcache, keeping its (depot_manifest).manifest name.</summary>
    public InstallResult InstallManifestFile(string manifestPath)
    {
        lock (_installLock) return InstallManifestFileLocked(manifestPath);
    }

    private InstallResult InstallManifestFileLocked(string manifestPath)
    {
        string? dir = steam.DepotCacheDir;
        if (dir is null) return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);
        // Same shape rule as InstallZip (F-03): Steam only reads <depot>_<gid>.manifest, so anything else
        // ("1234.manifest", a browser's "123_456 (1).manifest") would be a dead file. Refuse, never rename.
        string name = Path.GetFileName(manifestPath);
        if (!ManifestNameRegex().IsMatch(name))
            return InstallResult.Fail(string.Format(Resources.Strings.Installer_Err_ManifestNameRefused, name));
        try
        {
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, name);
            // Content-addressed name → identical bytes if it already exists. Skip (counts as installed)
            // rather than overwrite, which would needlessly fail when Steam has the file open.
            if (!File.Exists(dest))
            {
                AtomicFile.Write(dest, p => File.Copy(manifestPath, p, overwrite: true));
                StampNow(dest);
            }
            return new InstallResult(LuaInstalled: false, ManifestCount: 1, Failed: [], Error: null);
        }
        catch (Exception ex)
        {
            return InstallResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Extract a manifest zip into Steam: the .lua → stplug-in (renamed to &lt;appid&gt;.lua),
    /// every *.manifest → depotcache. Zips may carry no manifests — that's fine. Best-effort.
    /// <paramref name="forceLocked"/> keeps manifest pins (for Denuvo fixes).
    /// </summary>
    public InstallResult InstallZip(string zipPath, long appId, bool forceLocked = false, string? source = null)
    {
        lock (_installLock) return InstallZipLocked(zipPath, appId, forceLocked, source);
    }

    private InstallResult InstallZipLocked(string zipPath, long appId, bool forceLocked, string? source)
    {
        string? plugDir = steam.StPlugInDir;
        string? depotDir = steam.DepotCacheDir;
        if (plugDir is null || depotDir is null)
            return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);

        ZipArchive archive;
        try { archive = ZipFile.OpenRead(zipPath); }
        catch (Exception ex) { return InstallResult.Fail(string.Format(Resources.Strings.Installer_Err_CouldntOpenDownload, ex.Message)); }

        bool luaInstalled = false;
        int manifestCount = 0;
        var failed = new List<string>();
        string? rejected = null; // first content-screening refusal, if any

        using (archive)
        {
            try { Directory.CreateDirectory(plugDir); } catch { /* reported per-file below */ }
            try { Directory.CreateDirectory(depotDir); } catch (Exception ex) { AppLog.Log($"install: could not create the depotcache folder: {ex.GetType().Name}: {ex.Message}"); }

            var luaEntry = SelectLuaEntry(archive, appId);
            if (luaEntry is null)
            {
                var luas = archive.Entries
                    .Where(e => e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).Select(e => e.Name).ToList();
                if (luas.Count > 0)
                {
                    rejected = $"Refused the zip's lua: no {appId}.lua or {appId}_<build>.lua in it.";
                    failed.AddRange(luas);
                }
            }

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // skip directory entries

                string name = entry.Name;
                bool isLua = name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
                bool isManifest = name.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase);
                if (!isLua && !isManifest) continue; // ignore anything else
                if (isLua && entry != luaEntry) continue; // only the selected lua is ever written

                // F-03: entry.Name with a drive letter ("D:x.manifest") makes Path.Combine return the second
                // argument, escaping depotcache. Only the real <depot>_<gid>.manifest shape is written.
                if (isManifest && !ManifestNameRegex().IsMatch(name))
                {
                    rejected ??= "Refused a manifest whose file name is not <depot>_<manifest>.manifest.";
                    failed.Add(name);
                    continue;
                }

                // The lua is forced to <appid>.lua; manifests keep their (depot_manifest) name.
                string dest = isLua
                    ? Path.Combine(plugDir, $"{appId}.lua")
                    : Path.Combine(depotDir, name);

                // Manifest filenames are content-addressed (the id is a hash of the content), so an
                // existing one is byte-identical — skip it. Avoids needless work and, importantly, the
                // "file in use" failure when Steam is running and already has that manifest open.
                if (isManifest && File.Exists(dest))
                {
                    manifestCount++;
                    continue;
                }

                try
                {
                    if (isLua)
                    {
                        // Extract to a temp file, then write the (possibly manifest-stripped) lua.
                        string tmp = Path.Combine(Path.GetTempPath(), $"luatools_{Guid.NewGuid():N}.lua");
                        try
                        {
                            entry.ExtractToFile(tmp, overwrite: true);
                            // The ENTRY name is what carries the build id ("386940_18234567.lua"); `dest`
                            // has already been flattened to <appid>.lua above, so it can't be read from there.
                            string? buildId = BuildIdFromFileName(name);

                            WriteLua(tmp, dest, KeepPinsFor(buildId, forceLocked));
                            CaptureInstalled(appId, dest, buildId, source);
                            luaInstalled = true;
                            RecordLoaded(appId);
                        }
                        finally { try { File.Delete(tmp); } catch { /* best effort */ } }
                    }
                    else
                    {
                        AtomicFile.Write(dest, p => entry.ExtractToFile(p, overwrite: true));
                        PreserveManifestLastWriteTime(dest, entry.LastWriteTime);
                        manifestCount++;
                    }
                }
                catch (LuaValidationException ex)
                {
                    // A refusal, not an accident — keep the reason so the UI can say why instead of
                    // reporting a generic "couldn't write this file".
                    rejected ??= ex.Message;
                    failed.Add(name);
                }
                catch
                {
                    failed.Add(name); // e.g. file locked because Steam is running
                }
            }
        }

        return new InstallResult(luaInstalled, manifestCount, failed, Error: rejected);
    }
}
