using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Bulk appid → name lookup. Primary source is the Morrenus app list (a single static JSON,
/// ~341k entries incl. delisted apps, no rate limit); falls back to Steam's GetAppList.
/// Cached to disk and refreshed periodically. Used for game names; covers come from elsewhere.
/// </summary>
public class SteamAppListCache
{
    private const string MorrenusUrl = "https://applist.morrenus.xyz/";
    private const string SteamUrl = "https://api.steampowered.com/ISteamApps/GetAppList/v2/";

    private static readonly string DefaultCacheFile =
        Path.Combine(AppDataMigrator.CurrentDirectory, "steam-applist.json");
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);

    private readonly string _cacheFile;
    private readonly HttpClient _http;
    // Published once, whole: readers see either the empty map or a complete list, never one being filled
    // (the old concurrent map was filled row by row while GetName read it, and paid a second copy of ~341k
    // entries for its concurrency). volatile: GetName runs on any thread.
    private volatile IReadOnlyDictionary<long, string> _names = new Dictionary<long, string>();
    private readonly Lock _loadGate = new();
    private Task? _loadTask;

    public SteamAppListCache() : this(DefaultCacheFile, DnsFallbackHttpHandler.CreateDefault()) { }

    /// <summary>Test seam: a cache file under a temp dir and a stub handler, so the whole recovery chain
    /// (fresh cache → download → stale cache) runs with no %AppData% and no network.</summary>
    internal SteamAppListCache(string cacheFile, HttpMessageHandler handler)
    {
        _cacheFile = cacheFile;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
    }

    public string? GetName(long appid) => _names.TryGetValue(appid, out var n) ? n : null;

    /// <summary>How many names are loaded. For tests.</summary>
    internal int Count => _names.Count;

    /// <summary>Ensure the name list is loaded (from disk, or downloaded once). Safe to call repeatedly and from
    /// any thread: the gate makes two first callers share one load instead of each starting their own.</summary>
    public Task EnsureLoadedAsync()
    {
        lock (_loadGate)
            return _loadTask ??= LoadAsync();
    }

    private async Task LoadAsync()
    {
        // Fresh disk cache → use it.
        try
        {
            if (File.Exists(_cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(_cacheFile) < MaxAge)
            {
                var map = await ReadCacheFileAsync();
                if (map is { Count: > 0 })
                {
                    _names = map;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Log($"SteamAppList: fresh cache unreadable, downloading: {ex.GetType().Name}: {ex.Message}");
        }

        // Download fresh: Morrenus first (reliable, includes delisted), then Steam as a fallback.
        if ((await TryDownloadAsync(MorrenusUrl, flatArray: true) ?? await TryDownloadAsync(SteamUrl, flatArray: false))
            is { } downloaded)
        {
            _names = downloaded;
            await SaveAsync(downloaded);
            return;
        }

        // Both sources failed — fall back to a stale cache if we have one.
        try
        {
            if (File.Exists(_cacheFile) && await ReadCacheFileAsync() is { } stale)
                _names = stale;
        }
        catch (Exception ex) { AppLog.Log($"SteamAppList: cache read failed: {ex.GetType().Name}: {ex.Message}"); /* give up — names fall back to lua-parsed / appid */ }
    }

    /// <summary>One source into a fresh map, or null when it failed or held no names. Morrenus is a flat
    /// [{appid,name}]; Steam nests under applist.apps.</summary>
    private async Task<Dictionary<long, string>?> TryDownloadAsync(string url, bool flatArray)
    {
        try
        {
            await using var stream = await _http.GetStreamAsync(url);
            using var doc = await JsonDocument.ParseAsync(stream);
            var apps = flatArray
                ? doc.RootElement
                : doc.RootElement.GetProperty("applist").GetProperty("apps");

            var names = new Dictionary<long, string>();
            foreach (var app in apps.EnumerateArray())
            {
                // One malformed row is skipped, not fatal.
                if (app.ValueKind != JsonValueKind.Object ||
                    !app.TryGetProperty("appid", out var idEl) || idEl.ValueKind != JsonValueKind.Number ||
                    !idEl.TryGetInt64(out long id) ||
                    !app.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String)
                    continue;
                string? name = nameEl.GetString();
                if (!string.IsNullOrWhiteSpace(name)) names[id] = name;
            }
            return names.Count > 0 ? names : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Deserialize the on-disk list straight from the file. It holds ~341k names (well over 10 MB of JSON):
    /// the old <c>ReadAllTextAsync</c> first materialised all of it as one UTF-16 string, twice the file's
    /// size in memory, only to hand it to the parser and drop it. Streaming skips that copy entirely.
    /// </summary>
    private Task<Dictionary<long, string>?> ReadCacheFileAsync() => ReadListAsync(_cacheFile);

    internal static async Task<Dictionary<long, string>?> ReadListAsync(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, useAsync: true);
        return await JsonSerializer.DeserializeAsync<Dictionary<long, string>>(stream);
    }

    /// <summary>
    /// Serialize straight into a temp file, then move it over the cache: no whole-file string in memory, and
    /// a kill mid-write leaves the previous list intact instead of a truncated one (which used to cost the
    /// next launch a full re-download).
    /// </summary>
    private async Task SaveAsync(IReadOnlyDictionary<long, string> names)
    {
        try { await WriteListAsync(_cacheFile, names); }
        catch (Exception ex) // best effort, as before: a failed save must not fault the load task
        {
            AppLog.Log($"SteamAppList: cache write failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal static async Task WriteListAsync(string path, IReadOnlyDictionary<long, string> names)
    {
        string tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 64 * 1024, useAsync: true))
                await JsonSerializer.SerializeAsync(stream, names);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { /* best effort */ }
        }
    }
}
