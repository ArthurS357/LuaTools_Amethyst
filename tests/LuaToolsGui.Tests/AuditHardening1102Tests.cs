using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.10.2 pre-release audit, waves A (security) and B (performance): the netsh reservation, the CDP socket
/// target, the manifest screen's string/line-break blind spots, the mirror fallback on a GitHub 404, owner/repo
/// percent-escapes, the Hubcap key left in settings.json.bak, ADS/symlink/unbounded zip entries, the loopback
/// POST body ceiling, the Steam restart off the UI thread and the app-list cache's load gate.
/// </summary>
public sealed class AuditHardening1102Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AuditHardening1102Tests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
    }

    // ── SEC-H1: netsh is System32's, and the reservation names a SID ─────────────────────────────────

    [Fact]
    public void The_urlacl_reservation_runs_System32_netsh_from_System32_for_the_users_SID()
    {
        var psi = HttpServerService.UrlAclReservation(6767, "S-1-5-21-1004336348-1177238915-682003330-1001");

        psi.FileName.Should().Be(Path.Combine(Environment.SystemDirectory, "netsh.exe"));
        psi.WorkingDirectory.Should().Be(Environment.SystemDirectory);
        psi.Arguments.Should().Be(
            "http add urlacl url=http://127.0.0.1:6767/ sddl=D:(A;;GX;;;S-1-5-21-1004336348-1177238915-682003330-1001)");
        psi.Arguments.Should().NotContain("user=");
    }

    [Theory]
    [InlineData("S-1-5-21\" & calc & \"")]
    [InlineData("DOMAIN\\user")]
    [InlineData("")]
    public void Anything_but_a_SID_is_refused_before_it_reaches_an_elevated_command_line(string sid)
    {
        var act = () => HttpServerService.UrlAclReservation(6767, sid);

        act.Should().Throw<ArgumentException>();
    }

    // ── SEC-H2: the CDP socket only ever opens to Steam's loopback endpoint ──────────────────────────

    [Theory]
    [InlineData("ws://127.0.0.1:8080/devtools/page/ABC")]
    [InlineData("ws://localhost:8080/devtools/page/ABC")]
    [InlineData("ws://[::1]:8080/devtools/page/ABC")]
    public void Steams_loopback_CDP_socket_is_accepted(string url) =>
        CefInjectorService.IsLoopbackCdpWebSocketUrl(url).Should().BeTrue();

    [Theory]
    [InlineData("ws://evil.example:8080/devtools/page/ABC")]
    [InlineData("ws://127.0.0.1:9222/devtools/page/ABC")]
    [InlineData("wss://127.0.0.1:8080/devtools/page/ABC")]
    [InlineData("http://127.0.0.1:8080/devtools/page/ABC")]
    [InlineData("ws://192.168.0.10:8080/devtools/page/ABC")]
    [InlineData("ws://127.0.0.1.evil.example:8080/x")]
    [InlineData("/devtools/page/ABC")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_webSocketDebuggerUrl_is_refused(string? url) =>
        CefInjectorService.IsLoopbackCdpWebSocketUrl(url).Should().BeFalse();

    [Fact]
    public void The_bridge_route_map_is_built_once_not_per_call()
    {
        var field = typeof(CefInjectorService).GetField("MethodMap", BindingFlags.NonPublic | BindingFlags.Static);

        field.Should().NotBeNull();
        field!.IsInitOnly.Should().BeTrue();
    }

    // ── SEC-H3: a string continued past its line, and a library split from its member ───────────────

    [Fact]
    public void A_backslash_CRLF_continuation_no_longer_turns_the_next_quote_into_an_opening_one()
    {
        // Lua: the string is "a" + line break, closed by the quote on line 2; os.time() is live code.
        const string lua = "local s = \"a\\\r\n\" local t = os.time() --\"\r\naddappid(1)\r\n";

        LuaManifestValidator.Screen(lua).Rejected.Should().BeTrue();
    }

    [Fact]
    public void A_backslash_z_continuation_no_longer_hides_the_code_after_it()
    {
        const string lua = "local s = \"a\\z\n     \" local t = os.time() --\"\naddappid(1)\n";

        LuaManifestValidator.Screen(lua).Rejected.Should().BeTrue();
    }

    [Theory]
    [InlineData("do--[[x]]http_get(\"u\")end")]
    [InlineData("return--[[x]]os.time()")]
    [InlineData("local t = 1--[==[x]==]load(\"return 1\")()")]
    public void A_block_comment_counts_as_whitespace_and_cannot_glue_a_name_to_the_token_before_it(string lua)
    {
        // Lua reads a comment as whitespace; removing it with nothing in its place turned "do--[[x]]http_get"
        // into the identifier "dohttp_get", which no rule of the denylist matched.
        LuaManifestValidator.Screen(lua).Rejected.Should().BeTrue();
    }

    [Fact]
    public void The_code_screen_also_sees_a_name_after_a_block_comment()
    {
        LuaCodeValidator.Screen("if x then--[[x]]os.execute(\"calc\") end").Rejected.Should().BeTrue();
    }

    [Theory]
    [InlineData("local x = os\n.execute(\"calc\")")]
    [InlineData("local x = io\n  .popen(\"calc\")")]
    [InlineData("local f = load\n(\"return 1\")")]
    public void A_line_break_between_a_library_and_its_member_is_still_seen(string lua) =>
        LuaManifestValidator.Screen(lua).Rejected.Should().BeTrue();

    [Theory]
    [InlineData("local o = os\no.execute(\"calc\")")]
    [InlineData("local l = load\nl(\"return 1\")")]
    [InlineData("local p = package")]
    public void A_library_aliased_to_a_local_is_refused(string lua)
    {
        var result = LuaManifestValidator.Screen(lua);

        result.Rejected.Should().BeTrue();
        result.Reason.Should().Contain("sandbox removed");
    }

    [Fact]
    public void Line_continuations_keep_line_numbers_aligned_between_the_two_views()
    {
        const string lua = "local s = \"a\\\r\nb\\z\n\n  c\"\naddappid(1)\n";

        LuaManifestValidator.Strip(lua, blankStrings: false).Count(c => c == '\n')
            .Should().Be(LuaManifestValidator.Strip(lua, blankStrings: true).Count(c => c == '\n'))
            .And.Be(lua.Count(c => c == '\n'));
    }

    [Fact]
    public void A_real_manifest_that_merely_mentions_the_names_in_strings_and_comments_still_passes()
    {
        const string lua = """
            -- os, io and load are only words here
            addappid(1245620)
            addappid(1245621, 1, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")
            setManifestid(1245621, "7246395425404444426", 0)
            addappid(1245622, 0, "os io load package debug")
            """;

        var result = LuaManifestValidator.Screen(lua);

        result.Rejected.Should().BeFalse(result.Reason);
    }

    [Fact]
    public void The_application_code_screen_no_longer_cuts_a_line_at_a_double_dash_inside_a_string()
    {
        // The old per-line "--" cut saw only `local u = "x` and missed the call after the string.
        const string lua = "local u = \"x--y\" os.execute(\"calc\")";

        LuaCodeValidator.Screen(lua).Rejected.Should().BeTrue();
    }

    // ── SEC-H4: a GitHub 404 is the answer, not a reason to ask a mirror ─────────────────────────────

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private const string AssetUrl = "https://github.com/atom0s/Steamless/releases/download/v3.1.0.5/x.zip";

    [Fact]
    public async Task A_direct_404_never_falls_back_to_a_download_mirror()
    {
        var stub = new Stub(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var act = () => new GithubProxy(stub).DownloadAsync(AssetUrl, Path.Combine(_root, "x.zip"), progress: null);

        await act.Should().ThrowAsync<GithubProxy.AssetNotFoundException>();
        stub.Seen.Should().ContainSingle().Which.Host.Should().Be("github.com");
        File.Exists(Path.Combine(_root, "x.zip")).Should().BeFalse();
    }

    [Fact]
    public async Task Without_mirrors_a_failing_direct_download_asks_nobody_else()
    {
        var stub = new Stub(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));

        var act = () => new GithubProxy(stub).DownloadAssetAsync(AssetUrl, "atom0s", "Steamless",
            Path.Combine(_root, "x.zip"), progress: null, allowMirrors: false);

        await act.Should().ThrowAsync<HttpRequestException>();
        stub.Seen.Should().ContainSingle().Which.Host.Should().Be("github.com");
    }

    [Fact]
    public void An_unpinned_Steamless_digest_from_a_mirrored_release_is_refused()
    {
        var asset = new GithubAsset { Name = "Steamless.v3.2.0.0.-.by.atom0s.zip", Digest = "sha256:" + new string('a', 64) };

        SteamlessService.ResolveExpectedDigest(asset, servedByMirror: true).Should().BeNull();
        SteamlessService.ResolveExpectedDigest(asset, servedByMirror: false).Should().Be(new string('a', 64));
    }

    [Fact]
    public void The_pinned_Steamless_digest_still_wins_when_a_mirror_served_the_release()
    {
        var asset = new GithubAsset { Name = AppConfig.SteamlessPinnedAssetName, Digest = null };

        SteamlessService.ResolveExpectedDigest(asset, servedByMirror: true)
            .Should().Be(AssetIntegrity.ParseDigest(AppConfig.SteamlessPinnedSha256));
    }

    [Fact]
    public void Mirror_provenance_is_never_read_from_the_release_json()
    {
        var parsed = System.Text.Json.JsonSerializer.Deserialize<GithubRelease>(
            """{"tag_name":"v1","assets":[],"ServedByMirror":true,"servedByMirror":true}""");

        parsed!.ServedByMirror.Should().BeFalse("only GithubProxy.CameFromMirror may set it");
    }

    [Fact]
    public void The_mirror_copy_of_a_release_keeps_every_other_property()
    {
        // WithServedByMirror copies field by field: a property added to GithubRelease later must be copied too,
        // or every mirror-served release (the sensitive path) silently loses it.
        var original = new GithubRelease
        {
            TagName = "v9",
            PublishedAt = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero),
            Assets = [new GithubAsset()],
        };
        var copy = original.WithServedByMirror(true);

        copy.ServedByMirror.Should().BeTrue();
        foreach (var prop in typeof(GithubRelease).GetProperties().Where(p => p.Name != nameof(GithubRelease.ServedByMirror)))
        {
            object? value = prop.GetValue(original);
            value.Should().NotBe(prop.PropertyType.IsValueType ? Activator.CreateInstance(prop.PropertyType) : null,
                $"set {prop.Name} in this test so the copy is checked");
            prop.GetValue(copy).Should().Be(value, $"{prop.Name} must survive WithServedByMirror");
        }
    }

    // ── SEC-M1: no percent-escape in owner/repo ─────────────────────────────────────────────────────

    // Escapes of plain letters (%65 = e) are undone by Uri itself and compare as the real name; these survive it.
    [Theory]
    [InlineData("https://github.com/madoiscool%2FLuaTools/x")]
    [InlineData("https://github.com/owner/repo%2F..")]
    [InlineData("https://github.com/own%20er/repo")]
    [InlineData("https://github.com/owner/re%00po")]
    public void A_percent_escape_in_owner_or_repo_is_not_a_repo_url(string url)
    {
        var act = () => AppUpdateSources.OwnerRepoOf(url);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_plain_owner_repo_still_parses() =>
        AppUpdateSources.OwnerRepoOf("https://github.com/ArthurS357/LuaTools_Amethyst").Should()
            .Be(("ArthurS357", "LuaTools_Amethyst"));

    // ── SEC-M2: the migrated Hubcap key is not left in the clear in settings.json.bak ────────────────

    [Fact]
    public void Migrating_a_plaintext_Hubcap_key_leaves_no_plaintext_copy_on_disk()
    {
        const string secret = "hubcap-plaintext-secret-7f3a";
        File.WriteAllText(Path.Combine(_root, "settings.json"), $$"""{ "HubcapApiKey": "{{secret}}" }""");

        _ = new SettingsService(_root);

        foreach (string file in Directory.EnumerateFiles(_root))
            File.ReadAllText(file).Should().NotContain(secret, $"{Path.GetFileName(file)} must not keep the plaintext key");
        File.ReadAllText(Path.Combine(_root, "settings.json")).Should().Contain("dpapi:");
    }

    // ── SEC-M3: ADS names, symlinks and inflation past the cap ──────────────────────────────────────

    private string Zip(Action<ZipArchive> fill)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) fill(zip);
        return path;
    }

    private static void Add(ZipArchive zip, string name, string content, int? externalAttributes = null)
    {
        var entry = zip.CreateEntry(name);
        if (externalAttributes is { } attrs) entry.ExternalAttributes = attrs;
        using var w = new StreamWriter(entry.Open());
        w.Write(content);
    }

    [Theory]
    [InlineData("fix.dll:hidden")]
    [InlineData("bin/fix.dll:Zone.Identifier")]
    public void An_entry_naming_an_alternate_data_stream_is_blocked(string name)
    {
        string zip = Zip(z => Add(z, name, "x"));

        var analysis = FixAnalyzer.AnalyzeArchive(zip, Path.Combine(_root, "dest"));

        analysis.Blocked.Should().BeTrue();
        analysis.Findings.Should().Contain(f => f.Kind == FixFindingKind.AlternateDataStream);
    }

    [Fact]
    public void An_entry_with_the_unix_symlink_mode_is_blocked()
    {
        string zip = Zip(z => Add(z, "link.dll", "../../Windows/System32", unchecked((int)0xA1FF0000u)));

        var analysis = FixAnalyzer.AnalyzeArchive(zip, Path.Combine(_root, "dest"));

        analysis.Blocked.Should().BeTrue();
        analysis.Findings.Should().Contain(f => f.Kind == FixFindingKind.SymbolicLink);
    }

    [Fact]
    public void A_regular_file_mode_is_not_mistaken_for_a_symlink()
    {
        string zip = Zip(z => Add(z, "fix.dll", "x", unchecked((int)0x81A40000u)));

        FixAnalyzer.AnalyzeArchive(zip, Path.Combine(_root, "dest")).Blocked.Should().BeFalse();
    }

    [Fact]
    public void A_bounded_read_stops_at_the_cap_instead_of_trusting_the_declared_length()
    {
        using var big = new MemoryStream(new byte[100]);
        using var fits = new MemoryStream(new byte[100]);

        var act = () => FixAnalyzer.ReadBounded(big, 99);

        act.Should().Throw<InvalidDataException>();
        FixAnalyzer.ReadBounded(fits, 100).Should().HaveCount(100);
    }

    [Fact]
    public void A_zipped_manifest_that_inflates_past_the_cap_is_refused()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "x.manifest", new string('\0', 4096));
        byte[] data = ms.ToArray();

        var act = () => ManifestFile.Unwrap(data, max: 1024);

        act.Should().Throw<InvalidDataException>();
        ManifestFile.Unwrap(data, max: 4096).Should().HaveCount(4096);
    }

    // ── SEC-M4: a POST body has a ceiling; bad JSON is a 400 ────────────────────────────────────────

    private (HttpListener Listener, string BaseUrl) StartServer()
    {
        string steamRoot = Path.Combine(_root, "steam");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config", "stplug-in"));
        var settings = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        var cache = new CacheService(Path.Combine(_root, "cache"));
        var steam = new SteamService(settings);
        var vault = new LuaVault(() => steam.StPlugInDir, Path.Combine(_root, "vault"));
        var server = new HttpServerService(new LuaInstaller(steam, settings, cache, vault), steam, cache,
            new ServiceCollection().BuildServiceProvider(), NullLogger<HttpServerService>.Instance)
        {
            BaseDirectory = Path.Combine(_root, "app-bin"),
        };

        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var listener = new HttpListener();
        string baseUrl = $"http://127.0.0.1:{port}";
        listener.Prefixes.Add(baseUrl + "/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                while (listener.IsListening)
                    _ = server.HandleRequest(await listener.GetContextAsync());
            }
            catch (Exception) { /* listener stopped */ }
        });
        return (listener, baseUrl);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient http, string url, string body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8) };
        req.Headers.TryAddWithoutValidation(HttpServerService.TokenHeader, HttpServerService.SessionToken);
        return await http.SendAsync(req);
    }

    [Theory]
    [InlineData("/log")]
    [InlineData("/add/730")]
    [InlineData("/add-source/730")]
    [InlineData("/download/730")]
    [InlineData("/open-url")]
    public async Task A_body_past_the_ceiling_is_refused_with_413(string path)
    {
        var (listener, baseUrl) = StartServer();
        using var http = new HttpClient();
        try
        {
            using var res = await Post(http, baseUrl + path,
                "{\"message\":\"" + new string('x', HttpServerService.MaxBodyChars + 10) + "\"}");

            res.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
        finally { listener.Stop(); }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("{\"source\":1}")]
    [InlineData("{\"apiName\":{\"x\":1}}")]
    public async Task A_download_request_that_is_not_a_JSON_object_is_a_400_not_a_500(string body)
    {
        var (listener, baseUrl) = StartServer();
        using var http = new HttpClient();
        try
        {
            using var res = await Post(http, baseUrl + "/download/730", body);

            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task A_body_under_the_ceiling_is_still_served()
    {
        var (listener, baseUrl) = StartServer();
        using var http = new HttpClient();
        try
        {
            using var res = await Post(http, baseUrl + "/log", "{\"message\":\"" + new string('x', 4000) + "\"}");

            res.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally { listener.Stop(); }
    }

    // ── SEC-M7 follow-up: a held save is caught before anything is written ──────────────────────────

    [Fact]
    public void A_save_held_open_by_another_process_is_detected_before_the_restore_writes()
    {
        string save = Path.Combine(_root, "slot1.sav");
        File.WriteAllText(save, "data");

        LuaToolsGui.Services.Backups.SaveBackupService.IsHeldOpen(save).Should().BeFalse();
        LuaToolsGui.Services.Backups.SaveBackupService.IsHeldOpen(Path.Combine(_root, "missing.sav")).Should().BeFalse();
        using (new FileStream(save, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            LuaToolsGui.Services.Backups.SaveBackupService.IsHeldOpen(save).Should().BeTrue("the game still has it open");
        LuaToolsGui.Services.Backups.SaveBackupService.IsHeldOpen(save).Should().BeFalse();
    }

    // ── PERF-H1: restarting Steam does not hold the caller ──────────────────────────────────────────

    [Fact]
    public async Task RestartSteamAsync_returns_to_the_caller_while_the_restart_runs_and_drops_a_second_request()
    {
        var steam = new SteamService(new SettingsService(Path.Combine(_root, "s1")));
        using var release = new ManualResetEventSlim();
        int callingThread = Environment.CurrentManagedThreadId;
        int restartThread = 0;
        int runs = 0;
        steam.RestartOverride = () =>
        {
            restartThread = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref runs);
            release.Wait(TimeSpan.FromSeconds(10));
            return true;
        };

        var sw = Stopwatch.StartNew();
        var first = steam.RestartSteamAsync();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2), "the caller is handed a task, not the restart");
        first.IsCompleted.Should().BeFalse();

        (await steam.RestartSteamAsync()).Should().BeNull("a restart is already under way");

        release.Set();
        (await first).Should().BeTrue();
        runs.Should().Be(1);
        restartThread.Should().NotBe(callingThread);

        // Free again once the first one finished.
        (await steam.RestartSteamAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task Every_restart_path_shares_one_gate()
    {
        // The store-page bridge and the post-install restart on Fixes call RestartSteam() directly: while the
        // app's own restart is still stopping Steam they must not stop/start it a second time.
        var steam = new SteamService(new SettingsService(Path.Combine(_root, "s3")));
        using var release = new ManualResetEventSlim();
        steam.RestartOverride = () => { release.Wait(TimeSpan.FromSeconds(10)); return true; };

        var first = steam.RestartSteamAsync(); // holds the gate before it returns
        try
        {
            steam.RestartSteam().Should().BeFalse("skipped: another restart is still running");
        }
        finally
        {
            release.Set();
        }
        (await first).Should().BeTrue();
    }

    [Fact]
    public async Task A_restart_that_throws_reports_failure_instead_of_faulting()
    {
        var steam = new SteamService(new SettingsService(Path.Combine(_root, "s2")))
        {
            RestartOverride = () => throw new InvalidOperationException("boom"),
        };

        (await steam.RestartSteamAsync()).Should().BeFalse();
    }

    [Fact]
    public void No_view_model_restarts_Steam_synchronously()
    {
        string vms = Path.Combine(RepoRoot(), "src", "LuaToolsGui", "ViewModels");
        foreach (string file in new[] { "MainViewModel.cs", "ManageViewModel.cs", "BuildsViewModel.cs" })
            File.ReadAllText(Path.Combine(vms, file)).Should().NotContain("_steam.RestartSteam()", file);
    }

    // ── PERF-H3: one load, one published map ───────────────────────────────────────────────────────

    private sealed class SlowAppList : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(150, ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"appid":10,"name":"Counter-Strike"},{"appid":20,"name":"Team Fortress Classic"}]"""),
            };
        }
    }

    [Fact]
    public async Task Concurrent_first_callers_share_one_load()
    {
        var handler = new SlowAppList();
        var cache = new SteamAppListCache(Path.Combine(_root, "applist.json"), handler);
        using var start = new ManualResetEventSlim();

        // StartNew, not Run: Run would unwrap the returned task, and the test needs to compare those tasks.
        var callers = Enumerable.Range(0, 16)
            .Select(_ => Task.Factory.StartNew(() => { start.Wait(); return cache.EnsureLoadedAsync(); },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))
            .ToArray();
        start.Set();
        var loads = await Task.WhenAll(callers);
        await Task.WhenAll(loads);

        loads.Distinct().Should().ContainSingle("every caller awaits the same load");
        handler.Calls.Should().Be(1);
        cache.GetName(10).Should().Be("Counter-Strike");
        cache.Count.Should().Be(2);
    }

    [Fact]
    public void The_name_map_is_one_volatile_read_only_dictionary()
    {
        var field = typeof(SteamAppListCache).GetField("_names", BindingFlags.NonPublic | BindingFlags.Instance)!;

        field.FieldType.Should().Be(typeof(IReadOnlyDictionary<long, string>));
        field.GetRequiredCustomModifiers().Should().Contain(typeof(IsVolatile));
    }

    // ── PERF-M1: no second repaint of the default accent ────────────────────────────────────────────

    [Fact]
    public void Startup_reapplies_the_accent_only_when_it_is_not_the_default()
    {
        string app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", "App.xaml.cs"));

        app.Should().Contain("if (!ReferenceEquals(chosenAccent, Themes.AccentPalette.Amethyst))");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
