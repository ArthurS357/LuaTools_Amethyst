using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LuaToolsGui.Services;

public record DownloadState
{
    public string Status { get; set; } = "queued"; // queued, downloading, processing, done, error, cancelled
    public long BytesRead { get; set; }
    public long TotalBytes { get; set; }
    public string? CurrentApi { get; set; }
    public Dictionary<string, object> ApiErrors { get; set; } = new();
    public string? Error { get; set; }
    public string? InstalledPath { get; set; }
    public bool Success { get; set; }
    public string? Api { get; set; }
    public CancellationTokenSource? Cts { get; set; }

    /// <summary>When this state was created — used to evict the oldest finished entries so the tracking
    /// dictionary can't grow without bound over a long session.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>True once the download has reached a terminal state and the entry is safe to evict.</summary>
    public bool IsFinished => Status is "done" or "failed" or "error" or "cancelled";
}

public class HttpServerService : IHostedService
{
    private readonly LuaInstaller _installer;
    private readonly SteamService _steam;
    private readonly CacheService _cache;
    private readonly IServiceProvider _services;
    private readonly ILogger<HttpServerService> _log;
    private HttpListener? _listener;
    private CancellationTokenSource? _appCts;

    private readonly ConcurrentDictionary<long, DownloadState> _downloads = new();
    private List<ApiSource> _apiSources = new();
    private bool _apiSourcesLoaded = false;

    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "LuaTools", "downloads");

    // ── Access control ────────────────────────────────────────────────
    // This server exposes real side effects (install/remove a lua, launch a URL, restart Steam), so it
    // must not be drivable by any web page the user happens to have open. It used to answer every request
    // with `Access-Control-Allow-Origin: *` and no other check, which is exactly that hole: a browser
    // preflight succeeded, so any origin could POST to /open-url, /remove/{appid}, /add/{appid}, etc.
    //
    // Two layers gate every request (see Authorize), and there is no CORS at all:
    //   1. Host must be literal loopback — stops DNS rebinding (an attacker name resolving to 127.0.0.1
    //      arrives with its own Host header, so it no longer reaches the handlers).
    //   2. A per-launch token is REQUIRED. The only legitimate caller is CefInjectorService (the store
    //      page can't fetch localhost, that's why the CDP bridge exists), which attaches it from C#. Origin
    //      is deliberately not consulted: a GET by navigation or <img> sends none, so "no Origin" proved
    //      nothing and let any web page drive /remove, /add, /cancel and friends.
    // Routes also require their verb (MatchGet/MatchPost), so a side-effect route can't be hit by GET.
    //
    // The decision itself lives in LocalApiAccessPolicy so it is unit-testable; this class only supplies
    // the transport (reading headers, writing the 403).

    /// <summary>Per-launch shared secret. Read by <see cref="CefInjectorService"/>, which sends it on every
    /// bridge call; never written to disk and never leaves the machine.</summary>
    public static readonly string SessionToken = Guid.NewGuid().ToString("N");

    /// <summary>Header carrying <see cref="SessionToken"/>.</summary>
    public const string TokenHeader = "X-LuaTools-Token";

    /// <summary>Cap on retained per-app download states, so a long session can't grow _downloads without
    /// bound. Finished entries are evicted oldest-first once the cap is passed.</summary>
    private const int MaxTrackedDownloads = 256;

    /// <summary>Test seam: tests listen on a free port instead of the fixed 6767 (CefInjectorService's
    /// BaseUrl is separate and stays 6767).</summary>
    internal int Port { get; init; } = 6767;

    /// <summary>Directory searched for an override icon before falling back to the embedded resource.</summary>
    internal string BaseDirectory { get; init; } = AppContext.BaseDirectory;

    private string? _cachedIconJson;

    public HttpServerService(LuaInstaller installer, SteamService steam, CacheService cache,
        IServiceProvider services, ILogger<HttpServerService> logger)
    {
        _installer = installer;
        _steam = steam;
        _cache = cache;
        _services = services;
        _log = logger;
        Directory.CreateDirectory(TempDir);
    }

    private void LoadApiSources()
    {
        if (_apiSourcesLoaded) return;
        _apiSourcesLoaded = true;

        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "public", "api.json"),
            Path.Combine(AppContext.BaseDirectory, "api.json"),
        };
        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("api_list", out var list))
                    {
                        _apiSources = new();
                        foreach (var entry in list.EnumerateArray())
                        {
                            var name = entry.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                            // `url` is still REQUIRED to accept an entry, so which entries load is
                            // unchanged, but it is deliberately not stored — see the ApiSource remarks.
                            var url = entry.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                            var enabled = !entry.TryGetProperty("enabled", out var en) || en.GetBoolean();
                            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url) && enabled)
                                _apiSources.Add(new ApiSource(name));
                        }
                    }
                    _log.LogInformation("Loaded {Count} API sources from api.json", _apiSources.Count);
                    return;
                }
                catch (Exception ex)
                {
                    _log.LogWarning("Failed to parse api.json: {Message}", ex.Message);
                }
            }
        }
        _log.LogWarning("api.json not found — using fallback sources");
        _apiSources = new() { new("Ryuu"), new("Sushi") };
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _appCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        try { _listener.Start(); }
        catch (HttpListenerException)
        {
            _log.LogWarning("HttpListener could not start on 127.0.0.1:6767 — attempting netsh reservation");
            try
            {
                // REGISTERED EXCEPTION to the fork's "no UAC" rule (1.7.9, option A). This is the only
                // elevation in the app: Start() above failed, so no URL ACL covers the prefix, and adding one
                // needs admin rights. It runs once, only after that failure, only for netsh, and only for the
                // current user; with no reservation the store-page plugin has no backend at all. Whether it
                // ever fires on a clean machine is unconfirmed (Pendencias_e_Decisoes, "Decisões abertas"):
                // if it does, option B moves the reservation into the installer and this block goes away.
                // ElevationGuardTests fails on a `Verb = "runas"` anywhere else; luatools-fork-policy §4
                // lists this line as the known exception. Do not copy it.
                //
                // A reservation left by an old version for Everyone (S-1-1-0) makes the add below fail with
                // "already exists", so it goes first. Reading it needs no elevation. Known limit: while that old
                // reservation lets Start() succeed, this block never runs (no UAC prompt on a healthy start).
                if (IsEveryoneReservation(ReadUrlAcl(Port)))
                    RunAndWait(UrlAclRemoval(Port));
                RunAndWait(UrlAclReservation(Port, CurrentUserSid()));
                _listener.Start();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Failed to start HTTP server on :6767");
                return Task.CompletedTask;
            }
        }

        _log.LogInformation("HTTP server listening on http://127.0.0.1:6767");
        _ = Task.Run(() => ListenLoop(_appCts.Token), _appCts.Token);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The elevated <c>netsh http add urlacl</c> for <paramref name="port"/>, reserved for THIS user only.
    /// <c>user=Everyone</c> handed the reservation to every account on the machine; a <c>user="DOMAIN\name"</c>
    /// built from the environment put a name nobody validated inside quotes on an elevated command line.
    /// An SDDL with the SID (<c>S-1-5-…</c>, digits and dashes only) has nothing to escape. netsh is named by its
    /// full System32 path and runs from there: a bare "netsh" under ShellExecute is searched for, current
    /// directory included, and this runs as administrator.
    /// </summary>
    internal static System.Diagnostics.ProcessStartInfo UrlAclReservation(int port, string sid)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(sid, @"^S-1(-\d+)+$"))
            throw new ArgumentException("Not a SID.", nameof(sid));
        return ElevatedNetsh($"http add urlacl url=http://127.0.0.1:{port}/ sddl=D:(A;;GX;;;{sid})");
    }

    /// <summary>The elevated delete of <paramref name="port"/>'s reservation, run only for an Everyone one.</summary>
    internal static System.Diagnostics.ProcessStartInfo UrlAclRemoval(int port) =>
        ElevatedNetsh($"http delete urlacl url=http://127.0.0.1:{port}/");

    private static System.Diagnostics.ProcessStartInfo ElevatedNetsh(string arguments) =>
        new(NetshPath, arguments)
        { Verb = "runas", UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory, CreateNoWindow = true };

    private static string NetshPath => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    /// <summary>True when a <c>netsh http show urlacl</c> listing grants Everyone. Matched on the SDDL, which
    /// is not localized (the account name is: "Everyone", "Todos", …).</summary>
    internal static bool IsEveryoneReservation(string listing) =>
        listing.Contains(";;;WD)", StringComparison.OrdinalIgnoreCase)
        || listing.Contains(";;;S-1-1-0)", StringComparison.OrdinalIgnoreCase);

    private static string ReadUrlAcl(int port)
    {
        using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            NetshPath, $"http show urlacl url=http://127.0.0.1:{port}/")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Environment.SystemDirectory,
        });
        if (proc is null) return "";
        var output = proc.StandardOutput.ReadToEndAsync();
        return output.Wait(3000) ? output.Result : "";
    }

    private static void RunAndWait(System.Diagnostics.ProcessStartInfo psi)
    {
        using var proc = System.Diagnostics.Process.Start(psi);
        proc?.WaitForExit(3000);
    }

    private static string CurrentUserSid()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The current user has no SID.");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _appCts?.Cancel();
        try { _listener?.Stop(); } catch { }
        return Task.CompletedTask;
    }

    /// <summary>ERROR_OPERATION_ABORTED: what a pending <c>GetContextAsync</c> faults with when the listener is
    /// stopped or closed under it.</summary>
    private const int ErrorOperationAborted = 995;

    internal static bool IsShutdownAbort(Exception? ex) =>
        ex?.GetBaseException() is HttpListenerException { ErrorCode: ErrorOperationAborted };

    /// <summary>Observes the fault of an abandoned accept (so it never reaches UnobservedTaskException):
    /// 995 is silent, anything else is logged. Returns the continuation so tests can await it.</summary>
    internal static Task ObserveAbandoned(Task pending) =>
        pending.ContinueWith(static t =>
        {
            if (!IsShutdownAbort(t.Exception))
                AppLog.Log($"HTTP accept faulted after cancel: {LogSanitizer.Sanitize(t.Exception)}");
        }, TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>
    /// <c>GetContextAsync().WaitAsync(ct)</c> that does not leak the abandoned accept. <c>WaitAsync</c> gives
    /// up on cancel but the accept keeps running, and when the listener is later stopped it faults with 995;
    /// nobody awaits it, so it surfaced as an UnobservedTask line in crash.log on every shutdown. The 995 is
    /// swallowed here; any other fault of the abandoned accept is still reported.
    /// </summary>
    internal static async Task<HttpListenerContext> AcceptAsync(HttpListener listener, CancellationToken ct)
    {
        var pending = listener.GetContextAsync();
        try
        {
            return await pending.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            _ = ObserveAbandoned(pending);
            throw;
        }
    }

    private async Task ListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener?.IsListening == true)
        {
            try
            {
                var ctx = await AcceptAsync(_listener, ct);
                _ = Task.Run(() => HandleRequest(ctx), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (HttpListenerException ex)
            {
                if (!IsShutdownAbort(ex)) AppLog.Log($"HTTP listener stopped: {LogSanitizer.Sanitize(ex)}");
                break;
            }
            catch (Exception ex) { AppLog.Log($"HTTP listener: unexpected error in the accept loop: {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    internal async Task HandleRequest(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var resp = ctx.Response;

        resp.ContentType = "application/json; charset=utf-8";

        // Gate BEFORE any routing: an unauthorized caller must not be able to reach a handler, and must
        // not receive CORS headers that would let it read the response either.
        if (!Authorize(req))
        {
            resp.StatusCode = 403;
            await TryWriteAsync(resp, JsonErr("Forbidden"));
            resp.Close();
            return;
        }

        try
        {
            string? path = req.Url?.AbsolutePath.TrimEnd('/');
            // Log everything except the noisy status poll.
            if (path is not null && !path.StartsWith("/add-status/") && !path.StartsWith("/has/"))
                AppLog.Log($"HTTP {req.HttpMethod} {path}");
            (int status, string body) = path switch
            {
                var p when MatchGet(req.HttpMethod, p, "/has/{appid}", out var id) => await HandleHas(id),
                // Steam-plugin headless add: reflects the app's real DownloadViewModel.
                var p when MatchPost(req.HttpMethod, p, "/add/{appid}", out var id) => await HandleAdd(id, req),
                var p when MatchGet(req.HttpMethod, p, "/add-status/{appid}", out var id) => HandleAddStatus(id),
                var p when MatchPost(req.HttpMethod, p, "/add-source/{appid}", out var id) => await HandleAddSource(id, req),
                var p when MatchPost(req.HttpMethod, p, "/check-sources/{appid}", out var id) => await HandleCheckSources(id),
                var p when MatchPost(req.HttpMethod, p, "/download/{appid}", out var id) => await HandleDownload(id, req),
                var p when MatchGet(req.HttpMethod, p, "/download-status/{appid}", out var id) => HandleStatus(id),
                var p when MatchPost(req.HttpMethod, p, "/cancel/{appid}", out var id) => HandleCancel(id),
                var p when MatchPost(req.HttpMethod, p, "/remove/{appid}", out var id) => HandleRemove(id),
                var p when MatchPost(req.HttpMethod, p, "/open/fix/{appid}", out var id) => HandleOpenFix(id),
                "/open/settings" when req.HttpMethod == "POST" => HandleOpenSettings(),
                "/open-url" when req.HttpMethod == "POST" => await HandleOpenUrl(req),
                "/restart-steam" when req.HttpMethod == "POST" => HandleRestartSteam(),
                "/check-updates" when req.HttpMethod == "POST" => await HandleCheckUpdates(),
                "/loaded-apps" when req.HttpMethod == "GET" => await HandleReadLoadedApps(),
                "/loaded-apps" when req.HttpMethod == "POST" => HandleDismissLoadedApps(),
                "/api-list" when req.HttpMethod == "GET" => HandleApiList(),
                "/icon" when req.HttpMethod == "GET" => HandleIcon(),
                "/backup/index" when req.HttpMethod == "GET" => HandleBackupIndex(),
                "/backup/status" when req.HttpMethod == "GET" => HandleBackupStatus(req),
                "/backup/install" when req.HttpMethod == "POST" => await HandleBackupInstall(req),
                // CefInjectorService's methodMap routes the plugin's "Logger" here. Without this route the
                // bridge call 404s and the frontend's diagnostics are silently dropped.
                "/log" when req.HttpMethod == "POST" => await HandleLog(req),
                _ => (404, JsonErr("Not found")),
            };

            resp.StatusCode = status;
            await TryWriteAsync(resp, body);
        }
        catch (PayloadTooLargeException)
        {
            resp.StatusCode = 413;
            await TryWriteAsync(resp, JsonErr("Request body too large"));
        }
        catch (JsonException)
        {
            resp.StatusCode = 400;
            await TryWriteAsync(resp, JsonErr("Invalid JSON"));
        }
        catch (Exception ex)
        {
            // The exception text can carry local paths and other internals. Log it locally; tell the
            // caller only that the request failed.
            _log.LogWarning(ex, "Unhandled error serving {Method} {Path}", req.HttpMethod, req.Url?.AbsolutePath);
            resp.StatusCode = 500;
            await TryWriteAsync(resp, JsonErr("Internal error"));
        }
        finally
        {
            resp.Close();
        }
    }

    /// <summary>Most a POST body may carry, in characters. Every route takes a few short fields; the plugin's
    /// Logger is the largest and is cut at 2,000 characters anyway (<see cref="ForLog"/>).</summary>
    internal const int MaxBodyChars = 64 * 1024;

    private sealed class PayloadTooLargeException() : Exception("Request body too large");

    /// <summary>The request body, refused (HTTP 413, through <see cref="HandleRequest"/>) past
    /// <see cref="MaxBodyChars"/>: any local page can POST here, and a body read whole had no ceiling.</summary>
    private static async Task<string> ReadBodyAsync(HttpListenerRequest req)
    {
        if (req.ContentLength64 > MaxBodyChars * 4L) throw new PayloadTooLargeException(); // UTF-8: at most 4 bytes a char
        using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
        char[] buf = new char[MaxBodyChars + 1];
        int read = await reader.ReadBlockAsync(buf, 0, buf.Length);
        if (read > MaxBodyChars) throw new PayloadTooLargeException();
        return new string(buf, 0, read);
    }

    /// <summary>Write the answer, ignoring a client that already hung up: its disconnect must not surface as an
    /// unobserved fault of the request task.</summary>
    private static async Task TryWriteAsync(HttpListenerResponse resp, string body)
    {
        try { await resp.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body)); }
        catch (HttpListenerException) { /* client hung up before we could answer */ }
        catch (IOException) { /* same */ }
        catch (ObjectDisposedException) { /* same */ }
    }

    /// <summary>Match a "/segment/{appid}" pattern and parse the appid. Parsing here (rather than
    /// <c>long.Parse</c> at each call site) means a non-numeric appid simply fails to match and falls
    /// through to 404, instead of throwing and surfacing as a 500.</summary>
    internal static bool MatchGet(string method, string? path, string pattern, out long id) =>
        MatchPath(method == "GET", path, pattern, out id);

    // F-02: this used to be an alias of MatchGet that ignored the verb, so every side-effect route also
    // answered GET (and a GET by navigation or <img> carries no Origin).
    internal static bool MatchPost(string method, string? path, string pattern, out long id) =>
        MatchPath(method == "POST", path, pattern, out id);

    private static bool MatchPath(bool verbMatches, string? path, string pattern, out long id)
    {
        id = 0;
        if (!verbMatches || path is null) return false;
        var parts = pattern.TrimEnd('/').Split('/');
        var pathParts = path.Split('/');
        if (parts.Length != pathParts.Length) return false;
        string raw = "";
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith("{")) { raw = pathParts[i]; continue; }
            if (!string.Equals(parts[i], pathParts[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return long.TryParse(raw, out id);
    }

    /// <summary>Transport adapter: pull the two headers the policy needs off the request and let
    /// <see cref="LocalApiAccessPolicy"/> decide. The decision itself lives there so it can be unit-tested
    /// (<see cref="HttpListenerRequest"/> is sealed and cannot be constructed by a test).</summary>
    private static bool Authorize(HttpListenerRequest req) =>
        LocalApiAccessPolicy.Evaluate(req.Headers["Host"], req.Headers[TokenHeader], SessionToken);

    // ── Endpoint handlers ─────────────────────────────────────────────

    private Task<(int, string)> HandleHas(long appId)
    {
        var exists = _installer.ReadInstalledLua(appId) != null;
        return Task.FromResult((200, Json(new { success = true, exists })));
    }

    // ── Steam-plugin add: drive + reflect the real DownloadViewModel ──

    /// <summary>Trigger the fully headless add (PluginAddService — dynamic sources, Hubcap, key-gating,
    /// usage, FastFetch auto-download). Uses services only; the app window is never touched.</summary>
    private async Task<(int, string)> HandleAdd(long appId, HttpListenerRequest req)
    {
        // The store page passes the game name it already displays, so PluginAddService can skip a
        // lua.tools /details lookup. Best-effort: a missing/blank name just falls back to a fetch.
        string? name = null;
        string body = await ReadBodyAsync(req);
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("name", out var n))
                name = n.GetString();
        }
        catch (Exception ex) { AppLog.Log($"HTTP /add: request body is not valid JSON (name ignored): {ex.GetType().Name}: {ex.Message}"); }
        _services.GetRequiredService<PluginAddService>().Start(appId, name);
        return (200, Json(new { success = true }));
    }

    /// <summary>Serialize the headless add state so the plugin popup mirrors what the app would show.</summary>
    private (int, string) HandleAddStatus(long appId)
    {
        var svc = _services.GetRequiredService<PluginAddService>();
        var st = svc.GetState(appId);
        bool installed = _installer.ReadInstalledLua(appId) != null;
        if (st is null)
            return (200, Json(new { success = true, checking = false, sourcesLoaded = false, sources = Array.Empty<object>(), installed }));

        var sources = st.Sources.Select(s => (object)new
        {
            name = s.Name,
            displayName = s.DisplayName,
            status = s.Status,
            available = s.Available,
            canDownload = s.CanDownload,
            locked = s.Locked,
            needsKey = s.NeedsKey,
            stats = s.Stats,
            downloading = s.Downloading,
            progress = s.Progress,
            indeterminate = s.Indeterminate,
        }).ToList();

        return (200, Json(new
        {
            success = true,
            appid = st.AppId,
            checking = st.Checking,
            fastFetch = st.FastFetch,
            sourcesLoaded = st.SourcesLoaded,
            sources,
            installStatus = st.InstallStatus,
            installFailed = st.InstallFailed,
            error = st.Error,
            installed,
        }));
    }

    /// <summary>Plugin picked a source by name (FastFetch-off path) → download+install it headlessly.</summary>
    private async Task<(int, string)> HandleAddSource(long appId, HttpListenerRequest req)
    {
        string body = await ReadBodyAsync(req);
        string source = "";
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("source", out var s))
                source = s.GetString() ?? "";
        }
        catch (Exception ex) { AppLog.Log($"HTTP /add-source: request body is not valid JSON: {ex.GetType().Name}: {ex.Message}"); }
        AppLog.Log($"/add-source/{appId} body='{ForLog(body)}' parsed source='{ForLog(source)}'");
        if (string.IsNullOrWhiteSpace(source)) return (400, JsonErr("source is required"));

        _services.GetRequiredService<PluginAddService>().Pick(appId, source);
        return (200, Json(new { success = true }));
    }

    private async Task<(int, string)> HandleCheckSources(long appId)
    {
        // Dynamic source list from the app's real manifest backend (same call the app's
        // DownloadViewModel uses). Sources have no per-source URL — downloads go through
        // the app's authenticated proxy by source NAME (see HandleDownload).
        try
        {
            var api = _services.GetRequiredService<LuaToolsApiClient>();
            var statuses = await api.CheckSourcesAsync(appId.ToString());
            var results = statuses
                .Select(kv => (object)new { name = kv.Key, available = kv.Value == "available", url = (string?)null })
                .ToList();
            return (200, Json(new { success = true, results }));
        }
        catch (Exception ex)
        {
            return (200, Json(new { success = false, error = Scrub("check-sources", ex), results = Array.Empty<object>() }));
        }
    }

    private static string StringOrEmpty(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private async Task<(int, string)> HandleDownload(long appId, HttpListenerRequest req)
    {
        string body = await ReadBodyAsync(req);

        // Malformed JSON surfaces as JsonException, answered 400 by HandleRequest; a non-object is the same mistake.
        var json = JsonSerializer.Deserialize<JsonElement>(body);
        if (json.ValueKind != JsonValueKind.Object)
            return (400, JsonErr("source is required"));
        // Download is by source NAME (the app's authenticated proxy resolves it). Accept
        // "source" or legacy "apiName".
        // A non-string value is a malformed request (400), not a GetString() throw answered 500.
        string source = json.TryGetProperty("source", out var s) ? StringOrEmpty(s)
            : json.TryGetProperty("apiName", out var a) ? StringOrEmpty(a) : "";

        if (string.IsNullOrWhiteSpace(source))
            return (400, JsonErr("source is required"));

        if (_downloads.TryGetValue(appId, out var existing) && existing.Status is "downloading" or "processing")
            return (409, JsonErr("Download already in progress for this app"));

        var cts = new CancellationTokenSource();
        var state = new DownloadState
        {
            Status = "queued",
            CurrentApi = source,
            Cts = cts,
        };
        _downloads[appId] = state;
        EvictFinishedDownloads();

        _ = DownloadAndInstallAsync(appId, source, cts.Token);

        return (200, Json(new { success = true }));
    }

    /// <summary>Drop the oldest FINISHED download states once the tracking dictionary passes its cap. States
    /// were previously kept forever, so a long-running session accumulated one entry per app touched.
    /// In-flight downloads are never evicted — the plugin is still polling those.</summary>
    private void EvictFinishedDownloads()
    {
        if (_downloads.Count <= MaxTrackedDownloads) return;
        foreach (var kv in _downloads
                     .Where(kv => kv.Value.IsFinished)
                     .OrderBy(kv => kv.Value.CreatedAt)
                     .Take(_downloads.Count - MaxTrackedDownloads)
                     .ToList())
            _downloads.TryRemove(kv.Key, out _);
    }

    private (int, string) HandleStatus(long appId)
    {
        if (!_downloads.TryGetValue(appId, out var state))
            return (200, Json(new { success = true, state = (object?)null }));

        var payload = new
        {
            status = state.Status,
            bytesRead = state.BytesRead,
            totalBytes = state.TotalBytes,
            currentApi = state.CurrentApi,
            apiErrors = state.ApiErrors.Count > 0 ? state.ApiErrors : null,
            error = state.Error,
            installedPath = state.InstalledPath,
            success = state.Success,
            api = state.Api,
        };
        return (200, Json(new { success = true, state = payload }));
    }

    private (int, string) HandleCancel(long appId)
    {
        if (_downloads.TryGetValue(appId, out var state) && state.Status is "queued" or "downloading" or "processing")
        {
            state.Cts?.Cancel();
            state.Status = "cancelled";
            state.Error = "Cancelled by user";
            _downloads[appId] = state;
            return (200, Json(new { success = true }));
        }
        // A store-page add (/add) never enters _downloads — its state lives in PluginAddService.
        if (_services.GetService<PluginAddService>()?.Cancel(appId) == true)
            return (200, Json(new { success = true }));
        return (200, Json(new { success = true, message = "Nothing to cancel" }));
    }

    private (int, string) HandleRemove(long appId)
    {
        try
        {
            _cache.RemoveLoadedAppId(appId); // also drop it from the "recently added" popup list
            var path = _installer.ReadInstalledLua(appId);
            if (path is not null)
            {
                // Same order as GameCleanupService: store any loose <appid>_<buildid>.lua first, or the next
                // Depots visit "discovers" it as new and re-creates the live lua being deleted here.
                _services.GetService<LuaVault>()?.AdoptLooseBuildLuas(appId);
                File.Delete(path);
                var disabled = Path.Combine(Path.GetDirectoryName(path)!, $"{appId}.lua.disabled");
                if (File.Exists(disabled)) File.Delete(disabled);
                _installer.NotifyRemoved(appId);
                return (200, Json(new { success = true, deleted = new[] { path }, count = 1 }));
            }
            return (200, Json(new { success = true, deleted = Array.Empty<string>(), count = 0 }));
        }
        catch (Exception ex)
        {
            return (500, JsonErr(Scrub("remove", ex)));
        }
    }

    // ── App-owned actions (surface the LuaTools GUI window; it does the real work) ──

    /// <summary>Open the Fixes page for a game (same as the fix:// protocol).</summary>
    private (int, string) HandleOpenFix(long appId)
    {
        return OnUiThread(() =>
        {
            var window = _services.GetRequiredService<MainWindow>();
            var fixes = _services.GetRequiredService<FixesViewModel>();
            window.RestoreFromTray();
            window.NavigateToFixes();
            _ = fixes.OpenForAppIdAsync(appId);
        });
    }

    /// <summary>Surface the app's own Settings page (replaces the plugin's settings panel).</summary>
    private (int, string) HandleOpenSettings()
    {
        return OnUiThread(() =>
        {
            var window = _services.GetRequiredService<MainWindow>();
            window.RestoreFromTray();
            window.NavigateToSettings();
        });
    }

    private (int, string) HandleRestartSteam()
    {
        var ok = _steam.RestartSteam();
        return (200, Json(ok
            ? new { success = true, error = (string?)null }
            : new { success = false, error = (string?)"Failed to restart Steam" }));
    }

    private async Task<(int, string)> HandleOpenUrl(HttpListenerRequest req)
    {
        string body = await ReadBodyAsync(req);

        string url = "";
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("url", out var u))
                url = u.GetString() ?? "";
        }
        catch { /* fall through to validation */ }

        // This hands a string to ShellExecute, so validate it as a real absolute http/https URI rather
        // than prefix-matching the text. A prefix check alone accepts things that are not the URL they
        // look like; parsing and then re-emitting Uri.AbsoluteUri means only a well-formed web address
        // ever reaches the shell.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            return (400, JsonErr("Invalid URL"));

        try
        {
            System.Diagnostics.Process.Start(SteamService.ShellOpenStartInfo(parsed.AbsoluteUri));
            return (200, Json(new { success = true }));
        }
        catch (Exception ex)
        {
            return (500, JsonErr(Scrub("open-url", ex)));
        }
    }

    private Task<(int, string)> HandleCheckUpdates()
    {
        try
        {
            // Frontend "Check for updates" → run the exact same update flow as Steam-open (app + plugin,
            // with the sync app-restart), so the button can't leave the backend out of sync with a freshly
            // updated plugin. Fire-and-forget: the flow may restart Steam and/or the app, so don't block the
            // HTTP response on it. Fall back to the plain checks if the app flow isn't wired yet.
            if (App.RunUpdateFlow is { } flow)
                _ = flow();
            else
            {
                _ = _services.GetRequiredService<UpdateService>().CheckAndStageAsync();
                _ = _services.GetRequiredService<PluginInstallerService>().AutoUpdateAsync();
            }
            return Task.FromResult((200, Json(new { success = true })));
        }
        catch (Exception ex)
        {
            return Task.FromResult((200, Json(new { success = false, error = Scrub("check-updates", ex) })));
        }
    }

    private async Task<(int, string)> HandleReadLoadedApps()
    {
        var ids = _cache.GetLoadedAppIds();
        // Resolve appid → game name so the plugin's "Added Games" popup shows names, not just numbers
        // (it renders item.name || item.appid). Names are best-effort — a missing one falls back to the id.
        var names = _services.GetRequiredService<SteamAppListCache>();
        try { await names.EnsureLoadedAsync(); } catch { /* offline / not cached yet → ids only */ }
        var apps = ids.Select(id => new { appid = id, name = names.GetName(id) }).ToList();
        return (200, Json(new { success = true, apps }));
    }

    private (int, string) HandleDismissLoadedApps()
    {
        _cache.ClearLoadedAppIds();
        return (200, Json(new { success = true }));
    }

    // ── Local manifest backup discovery + explicit restore (L4) ──────

    internal static bool TryParseStrictAppId(string? raw, out long appId)
    {
        appId = 0;
        if (string.IsNullOrEmpty(raw)) return false;
        foreach (char c in raw)
            if (c is < '0' or > '9') return false;
        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out appId)
            && appId is > 0 and <= uint.MaxValue;
    }

    private (int, string) HandleBackupIndex()
    {
        try
        {
            var backups = _services.GetRequiredService<ManifestBackupService>();
            var (enabled, index) = backups.GetIndex();
            var games = (index?.Games ?? []).Select(static g => new
            {
                appId = g.AppId,
                name = g.Name,
                updatedAtUtc = g.UpdatedAtUtc,
                manifestCount = g.ManifestCount,
                hasManifests = g.HasManifests,
                zipFile = g.ZipFile,
                zipSha256 = g.ZipSha256,
            }).ToList();
            return (200, Json(new
            {
                success = true,
                enabled,
                updatedAtUtc = index?.UpdatedAtUtc,
                games,
            }));
        }
        catch (Exception ex)
        {
            return (500, JsonErr(Scrub("backup/index", ex)));
        }
    }

    private (int, string) HandleBackupStatus(HttpListenerRequest req)
    {
        string[]? values = req.QueryString.GetValues("appid");
        if (values is not [var raw] || !TryParseStrictAppId(raw, out long appId))
            return (400, JsonErr("Invalid appid"));

        try
        {
            var st = _services.GetRequiredService<ManifestBackupService>().GetAppStatus(appId);
            return (200, Json(new
            {
                success = true,
                appId,
                enabled = st.Enabled,
                available = st.Available,
                hasManifests = st.HasManifests,
                manifestCount = st.ManifestCount,
                updatedAtUtc = st.UpdatedAtUtc,
            }));
        }
        catch (Exception ex)
        {
            return (500, JsonErr(Scrub("backup/status", ex)));
        }
    }

    private async Task<(int, string)> HandleBackupInstall(HttpListenerRequest req)
    {
        long appId;
        try
        {
            const int MaxBodyChars = 8192;
            using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
            char[] buf = new char[MaxBodyChars + 1];
            int read = await reader.ReadBlockAsync(buf, 0, buf.Length);
            if (read > MaxBodyChars) return (400, JsonErr("Invalid appid"));
            string body = new(buf, 0, read);

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (400, JsonErr("Invalid appid"));

            JsonElement? appIdEl = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals("appid", StringComparison.OrdinalIgnoreCase)) continue;
                if (appIdEl is not null) return (400, JsonErr("Invalid appid")); // ambiguous duplicate key
                appIdEl = prop.Value;
            }
            if (appIdEl is not { } el || !TryExtractAppId(el, out appId))
                return (400, JsonErr("Invalid appid"));
        }
        catch (JsonException)
        {
            return (400, JsonErr("Invalid appid"));
        }

        try
        {
            // A queued download for this game is about to write the same lua: let it finish instead of racing it.
            // (GetService: the queue is absent in hosts that only serve the backup routes.)
            if (_services.GetService<DownloadQueue>()?.FindActive(ManifestJobFactory.ManifestKey(appId)) is not null)
                return (409, JsonErr("Download already in progress for this app"));

            var ct = _appCts?.Token ?? CancellationToken.None;
            var res = await _services.GetRequiredService<ManifestBackupService>().RestoreAsync(appId, ct);
            if (res.Ok)
            {
                return (200, Json(new
                {
                    success = true,
                    appId,
                    luaInstalled = res.LuaInstalled,
                    manifestCount = res.ManifestCount,
                }));
            }

            return res.Failure switch
            {
                ManifestBackupRestoreFailure.Disabled => (409, JsonErr(res.Error ?? "Manifest backup is not enabled")),
                ManifestBackupRestoreFailure.NotFound => (404, JsonErr(res.Error ?? "No backup found for this app")),
                ManifestBackupRestoreFailure.SteamNotFound => (409, JsonErr(res.Error ?? "Steam is not located")),
                ManifestBackupRestoreFailure.VerificationFailed or ManifestBackupRestoreFailure.InstallRefused =>
                    (422, JsonErr(res.Error ?? "Backup verification failed")),
                _ => (500, JsonErr("Internal error")),
            };
        }
        catch (Exception ex)
        {
            return (500, JsonErr(Scrub("backup/install", ex)));
        }
    }

    private static bool TryExtractAppId(JsonElement el, out long appId)
    {
        appId = 0;
        return el.ValueKind switch
        {
            JsonValueKind.Number => el.TryGetInt64(out appId) && appId is > 0 and <= uint.MaxValue,
            JsonValueKind.String => TryParseStrictAppId(el.GetString(), out appId),
            _ => false,
        };
    }

    /// <summary>Diagnostics sink for the store-page frontend (its "Logger" bridge method). Writes into the
    /// same AppLog the rest of the bridge uses. Truncated so a runaway logger can't fill the file.</summary>
    private static async Task<(int, string)> HandleLog(HttpListenerRequest req)
    {
        string body = await ReadBodyAsync(req);

        string message = body;
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("message", out var m))
                message = m.GetString() ?? body;
        }
        catch { /* not JSON — log the raw body */ }

        // CR/LF neutralized: the body is attacker-controlled (any local page can POST here), and a raw
        // newline would let it forge what looks like a genuine log line.
        AppLog.Log("[plugin] " + ForLog(message));
        return (200, Json(new { success = true }));
    }

    /// <summary>Request text for a log line: CR/LF neutralized (a raw newline would forge a log line) and cut
    /// at <paramref name="max"/> characters (any local page can POST here).</summary>
    internal static string ForLog(string? text, int max = 2000)
    {
        string s = (text ?? "").Replace("\r", "\\r").Replace("\n", "\\n");
        return s.Length > max ? s[..max] + "…" : s;
    }

    /// <summary>Marshal a fire-and-forget UI action onto the WPF dispatcher and ack immediately.</summary>
    private (int, string) OnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return (500, JsonErr("App not ready"));
        dispatcher.InvokeAsync(() =>
        {
            try { action(); }
            catch (Exception ex) { _log.LogWarning("UI action failed: {Message}", ex.Message); }
        });
        return (200, Json(new { success = true }));
    }

    private (int, string) HandleApiList()
    {
        LoadApiSources();
        var apis = _apiSources.Select((s, i) => new { name = s.Name, index = i }).ToList();
        return (200, Json(new { success = true, apis }));
    }

    private (int, string) HandleIcon()
    {
        if (Volatile.Read(ref _cachedIconJson) is { } cached)
            return (200, cached);

        try
        {
            if (!TryReadIconBytes(BaseDirectory, out var bytes, out var mime))
                return (200, Json(new { success = false, dataUrl = "" }));

            var b64 = Convert.ToBase64String(bytes);
            var json = Json(new { success = true, dataUrl = $"data:{mime};base64,{b64}" });
            Interlocked.CompareExchange(ref _cachedIconJson, json, null);
            return (200, Volatile.Read(ref _cachedIconJson)!);
        }
        catch (Exception ex)
        {
            AppLog.Log($"HTTP: could not build the image data URL: {ex.GetType().Name}: {ex.Message}");
            return (200, Json(new { success = false, dataUrl = "" }));
        }
    }

    private static bool TryReadIconBytes(string baseDir, out byte[] bytes, out string mime)
    {
        var pngPath = Path.Combine(baseDir, "luatools-icon.png");
        if (File.Exists(pngPath))
        {
            bytes = File.ReadAllBytes(pngPath);
            mime = "image/png";
            return true;
        }

        var icoPath = Path.Combine(baseDir, "icon.ico");
        if (File.Exists(icoPath))
        {
            bytes = File.ReadAllBytes(icoPath);
            mime = "image/x-icon";
            return true;
        }

        if (ReadEmbeddedIcon() is { Length: > 0 } embedded)
        {
            bytes = embedded;
            mime = "image/x-icon";
            return true;
        }

        bytes = [];
        mime = "";
        return false;
    }

    /// <summary>Reads <c>icon.ico</c> from the assembly's compiled WPF resource container (<c>LuaTools.g.resources</c>),
    /// avoiding a duplicate loose copy in the publish folder and working without <c>Application.Current</c>.</summary>
    internal static byte[]? ReadEmbeddedIcon()
    {
        var asm = typeof(HttpServerService).Assembly;
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(static n => n.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase));
        if (resName is null) return null;

        using var container = asm.GetManifestResourceStream(resName);
        if (container is null) return null;

        using var reader = new System.Resources.ResourceReader(container);
        foreach (System.Collections.DictionaryEntry entry in reader)
        {
            if (entry.Key is string key
                && key.Equals("icon.ico", StringComparison.OrdinalIgnoreCase)
                && entry.Value is Stream stream)
            {
                using (stream)
                {
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }
        return null;
    }

    // ── Download worker ───────────────────────────────────────────────

    /// <summary>
    /// Run one plugin-initiated add through <see cref="DownloadQueue"/>, mirroring the queued item onto the
    /// <see cref="DownloadState"/> the store page polls.
    /// </summary>
    /// <remarks>
    /// The wire shape is unchanged — the frontend still polls the same status strings and the same
    /// bytesRead/totalBytes pair — but the work is now the app's one download path, so a bridge-initiated
    /// add appears on the Downloads page and can be cancelled, retried and reviewed there like any other.
    /// The queue also dedupes it against the same appid started from the app window, which is what the
    /// bridge's own duplicate check used to do on its own.
    /// </remarks>
    private async Task DownloadAndInstallAsync(long appId, string source, CancellationToken ct)
    {
        var state = _downloads[appId];
        try
        {
            state.Status = "downloading";
            state.BytesRead = 0;
            state.TotalBytes = 0;

            var jobs = _services.GetRequiredService<ManifestJobFactory>();
            var queue = _services.GetRequiredService<DownloadQueue>();

            // No confirm gate and no key-gated source: this endpoint has always gone through the
            // authenticated lua.tools proxy by source NAME, and there is no window to confirm on.
            var item = queue.Enqueue(jobs.CreateManifestJob(appId, source, needsKey: false, gameName: null));

            using var link = ct.Register(() => queue.Cancel(item));
            item.PropertyChanged += MirrorProgress;
            try
            {
                var result = await item.Completion;

                if (result is { Ok: true })
                {
                    state.Status = "done";
                    state.Success = true;
                    state.Api = source;
                    state.InstalledPath = result.InstalledPath;
                }
                else if (item.Status is DownloadStatus.Cancelled)
                {
                    state.Status = "cancelled";
                    state.Error = item.Message;
                }
                else
                {
                    state.Status = "failed"; // frontend startPolling shows failure UI on "failed"
                    state.Error = result?.Message ?? item.Message;
                }
            }
            finally { item.PropertyChanged -= MirrorProgress; }

            void MirrorProgress(object? _, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName is not (nameof(DownloadItem.BytesRead) or nameof(DownloadItem.Status)))
                    return;
                state.BytesRead = item.BytesRead;
                state.TotalBytes = item.TotalBytes ?? 0;
                if (item.Status is DownloadStatus.Installing) state.Status = "processing";
            }
        }
        catch (Exception ex)
        {
            state.Status = "failed"; // frontend startPolling shows failure UI on "failed"
            state.Error = LogSanitizer.Sanitize(ex.Message);
        }
        finally
        {
            state.Cts?.Dispose();
            state.Cts = null;
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────

    private static string Json(object obj) => JsonSerializer.Serialize(obj);
    /// <summary>Exception text can carry local paths and tokens: log it (sanitized), hand the caller a fixed string.</summary>
    private static string Scrub(string op, Exception ex)
    {
        AppLog.Log($"HTTP {op} failed: {LogSanitizer.Sanitize(ex)}");
        return "Internal error";
    }

    private static string JsonErr(string msg) => JsonSerializer.Serialize(new { success = false, error = msg });
}

/// <summary>
/// A manifest source, identified by NAME only.
/// <para>
/// This record used to carry <c>Url</c> and <c>SuccessCode</c> as well, and the built-in fallback list
/// hardcoded <c>http://167.235.229.108/&lt;appid&gt;</c> for the "Ryuu" source — plain HTTP to a bare IP,
/// for a payload that gets installed. Both fields were WRITE-ONLY: nothing ever read them.
/// <c>HandleApiList</c> projects just <c>{ name, index }</c> for the store-page plugin, and the actual
/// download runs through <see cref="LuaToolsApiClient.DownloadManifestAsync"/>, which resolves the source
/// BY NAME against lua.tools and fetches a signed HTTPS URL.
/// </para>
/// <para>
/// So the HTTP URL never produced a request — it was dead data that merely looked like an active
/// cleartext download path, and would have become one the moment somebody wired it up. Deleting the
/// fields removes the hazard outright, which is strictly better than gating a fetch that does not happen.
/// If direct-URL downloading is ever genuinely wanted, add it back deliberately and HTTPS-only, with the
/// same trust checks <see cref="GithubProxy.IsTrustedDownloadUrl"/> applies to release assets.
/// </para>
/// </summary>
internal record ApiSource(string Name);
