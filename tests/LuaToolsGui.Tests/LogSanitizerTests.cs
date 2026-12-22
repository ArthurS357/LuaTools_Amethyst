using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Covers credential redaction in log output.
///
/// <para>
/// The concrete case this exists for: <c>AuthService</c> throws
/// <c>$"Token exchange failed ({code}): {body}"</c>, where <c>body</c> is Supabase's raw token response.
/// The global crash handler writes <c>Exception.ToString()</c> to a plain-text file in the user's roaming
/// profile, so without this a single failed sign-in leaves working credentials on disk.
/// </para>
/// </summary>
public class LogSanitizerTests
{
    private const string Jwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dBjftJeZ4CVPmB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    [Fact]
    public void Redacts_a_supabase_token_response()
    {
        string body = $$"""{"access_token":"{{Jwt}}","refresh_token":"v1.MRq8v_v0Kk","expires_in":3600}""";

        string clean = LogSanitizer.Sanitize($"Token exchange failed (400): {body}");

        clean.Should().NotContain(Jwt);
        clean.Should().NotContain("v1.MRq8v_v0Kk");
        clean.Should().Contain("Token exchange failed (400)", "the diagnostic value must survive");
    }

    [Theory]
    [InlineData("access_token")]
    [InlineData("refresh_token")]
    [InlineData("token_hash")]
    [InlineData("code_verifier")]
    [InlineData("api_key")]
    [InlineData("password")]
    [InlineData("client_secret")]
    public void Redacts_known_secret_fields(string field)
    {
        string clean = LogSanitizer.Sanitize($$"""{"{{field}}":"s3cr3t-value-here"}""");

        clean.Should().NotContain("s3cr3t-value-here");
        clean.Should().Contain(field, "keeping the field name preserves the diagnostic");
        clean.Should().Contain(LogSanitizer.Redacted);
    }

    [Fact]
    public void Redacts_a_bare_jwt_anywhere_in_the_text() =>
        LogSanitizer.Sanitize($"apikey header was {Jwt} on that request")
            .Should().NotContain(Jwt).And.Contain(LogSanitizer.Redacted);

    [Fact]
    public void Redacts_a_hubcap_key() =>
        LogSanitizer.Sanitize("GET /api/v1/manifest/480?api_key=smm_0123456789abcdef0123456789abcdef")
            .Should().NotContain("smm_0123456789abcdef0123456789abcdef");

    [Theory]
    [InlineData("smm_0123456789abcdef0123456789abcdef")]  // today's prefix
    [InlineData("hc_0123456789abcdef0123456789abcdef")]   // a prefix Hubcap has not used yet
    [InlineData("smmv2_0123456789ABCDEF0123456789abcdef")]
    public void Redacts_any_key_shape_the_validator_would_let_through(string key)
    {
        // The sanitiser and HubcapService.IsValidKeyFormat have to move together: a key the app is willing
        // to send is a key that can reach a crash log. When the validator stopped requiring the literal
        // "smm_" prefix, a pattern still pinned to it would have walked straight past a live credential.
        string clean = LogSanitizer.Sanitize($"GET /api/v1/manifest/480 with {key}");

        clean.Should().NotContain(key);
        clean.Should().Contain(LogSanitizer.Redacted);
    }

    [Fact]
    public void Leaves_a_bare_hash_alone()
    {
        // Deliberate asymmetry: the underscore is required. The app logs SHA-256 digests on every download
        // review, and redacting every long hex run would gut exactly the diagnostics that exist to prove an
        // artefact was the one that was verified.
        const string digest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

        LogSanitizer.Sanitize($"digest {digest} matched the pin").Should().Contain(digest);
    }

    [Fact]
    public void Redacts_an_authorization_header_entirely()
    {
        // "Authorization" is itself a known secret-bearing field, so the whole value after it is redacted —
        // the scheme token included. That is stricter than redacting only the credential, and the stricter
        // outcome is the correct one to lock in: the header name still survives for diagnostics.
        string clean = LogSanitizer.Sanitize($"Authorization: Bearer {Jwt}");

        clean.Should().NotContain(Jwt);
        clean.Should().StartWith("Authorization:");
        clean.Should().Contain(LogSanitizer.Redacted);
    }

    [Fact]
    public void Redacts_secrets_inside_a_query_string() =>
        LogSanitizer.Sanitize("https://db.lua.tools/auth/v1/verify?token_hash=abc123def&type=magiclink")
            .Should().NotContain("abc123def");

    [Fact]
    public void Walks_the_inner_exception_chain()
    {
        var inner = new InvalidOperationException($$"""{"refresh_token":"{{Jwt}}"}""");
        var outer = new InvalidOperationException("outer failure", inner);

        LogSanitizer.Sanitize(outer).Should().NotContain(Jwt);
    }

    // ── Depot manifest names have the shape of a key ──────────────────────────

    [Theory]
    [InlineData("731_7617088375292372759.manifest")]
    [InlineData(@"Could not back up C:\Steam\depotcache\731_7617088375292372759.manifest: in use")]
    [InlineData("depot file /depotcache/4294967295_18446744073709551615.MANIFEST, 404")]
    public void Leaves_a_depot_manifest_name_readable(string message) =>
        LogSanitizer.Sanitize(message).Should().Be(message);

    [Theory]
    [InlineData("smm_0123456789abcdef0123456789abcdef.manifest")] // a real key wearing the extension
    [InlineData("smm_01234567890123456789012345678901.manifest")] // letter prefix, all-digit body
    [InlineData("731_0123456789abcdef0123456789abcdef.manifest")] // numeric prefix, hex body
    [InlineData("731_7617088375292372759")]                       // no extension
    [InlineData("731_7617088375292372759.manifest_key")]          // a longer word, not the extension
    [InlineData("731_761708837529237275912345.manifest")]         // longer than any manifest gid
    [InlineData("12345678901_7617088375292372759.manifest")]      // longer than any depot id
    public void Still_redacts_what_only_resembles_a_manifest_name(string token)
    {
        string clean = LogSanitizer.Sanitize($"key {token} rejected");

        clean.Should().Contain(LogSanitizer.Redacted).And.NotContain(token.Split('.')[0]);
    }

    [Fact]
    public void A_key_next_to_a_manifest_name_is_still_redacted() =>
        LogSanitizer.Sanitize("smm_0123456789abcdef0123456789abcdef refused 731_7617088375292372759.manifest")
            .Should().Be($"{LogSanitizer.Redacted} refused 731_7617088375292372759.manifest");

    // ── Shapes the engine's logs use. All values are made up. ─────────────────

    [Theory]
    // spdlog::to_hex, how Debug builds printed a depot key
    [InlineData("0000: 0a 1b 2c 3d 4e 5f 60 71 82 93 a4 b5 c6 d7 e8 f9", "0a 1b 2c", "0000: ")]
    [InlineData("Providing decryption key for depot 731: \n0000: 0A 1B 2C 3D 4E 5F\n0020: 60 71 82 93", "60 71 82", "depot 731")]
    // PICS access tokens
    [InlineData("addtoken(731, \"1234567890123456789\")", "1234567890123456789", "addtoken(731, ")]
    [InlineData("package 5 did not resolve (token=9876543210987)", "9876543210987", "package 5")]
    [InlineData("PICS token 18446744073709551615 sent", "18446744073709551615", "PICS token ")]
    // escaped bytes
    [InlineData(@"key bytes \xAA\xBB\xCC\xDD\xEE read", "xCC", "key bytes ")]
    [InlineData("""{"key":"\\x0a\\x1b\\x2c\\x3d"}""", "x2c", "\"key\"")]
    // CD keys: hyphenated, the engine's synthesised 4x4, and whatever setlegacycdkey was given
    [InlineData("using AAAAA-BBBBB-CCCCC", "BBBBB", "using ")]
    [InlineData("LegacyCDKey: appId=731 -> synthesised 1A2B-3C4D-5E6F-7G8H", "3C4D", "appId=731")]
    [InlineData("LegacyKey: app=731 answered locally (64 bytes, key 'my own key 42')", "own key", "app=731")]
    // the raw redeem URI
    [InlineData("TokeerBridge: HandleUri raw='\"amethysttool://redeem?code=FAKE-CODE-123\"'", "FAKE-CODE-123", "amethysttool://")]
    [InlineData("opened opensteamtool://redeem/abc123def", "abc123def", "opened ")]
    public void Redacts_what_the_engine_logs(string line, string secret, string kept)
    {
        string clean = LogSanitizer.Sanitize(line);

        clean.Should().NotContain(secret).And.Contain(kept).And.Contain(LogSanitizer.Redacted);
    }

    [Theory]
    [InlineData(@"depot 731 token file 731_7617088375292372759.manifest")]
    [InlineData("0000: see 731_7617088375292372759.manifest")]
    [InlineData("PICS reply app=731 token_sent=1 missing_token=0")]
    [InlineData("amethysttool: [log] level = \"info\"")]
    [InlineData("opened GUID 3F2504E0-4F89-11D3-9A0C-0305E82C3301")]
    [InlineData(@"loaded D:\x64\bin\game.exe at 0x1234: 10 bytes")]
    // SHA-256, both cases
    [InlineData("sha256: e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("steamclient64.dll SHA-256=E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855")]
    // GUIDs
    [InlineData("session 3f2504e0-4f89-11d3-9a0c-0305e82c3301 started")]
    [InlineData("CLSID {00000000-0000-0000-C000-000000000046}")]
    // AppIDs, depot ids, manifest gids
    [InlineData("appid=731 depot=732 gid=7617088375292372759")]
    [InlineData("addappid(4294967295, 1) setManifestid(732, \"7617088375292372759\")")]
    // timestamps
    [InlineData("[2026-12-06 15:19:41.867] [info] [tid=29000] [Log.cpp:87 Log::Init()] ready")]
    [InlineData("captured 2026-12-22T10:00:00.1234567-03:00")]
    // bytes with no dump offset: a signature the pattern loader could not find
    [InlineData("PatternLoader: signature 48 89 5C 24 08 57 48 83 EC 20 not found")]
    // sizes and counts
    [InlineData("downloaded 1048576 of 9876543210 bytes (123456 files)")]
    [InlineData("PICS reply: apps=1234567 tokens=7654321 cached: 65536")]
    // URLs with nothing sensitive in them
    [InlineData("GET http://gmrc.wudrm.com/manifest/7617088375292372759")]
    [InlineData("https://store.steampowered.com/app/731/?l=english&cc=us")]
    [InlineData("https://cdn.jsdelivr.net/gh/madoiscool/steam-monitor@pattern/steamclient/e3b0c44298fc1c149afbf4c8996fb924.toml")]
    [InlineData("steam://rungameid/731 and luatools://add/480")]
    public void Keeps_the_diagnostics_that_only_look_like_secrets(string line) =>
        LogSanitizer.Sanitize(line).Should().Be(line);

    // ── Must not destroy ordinary diagnostics ─────────────────────────────────

    [Theory]
    [InlineData("System.IO.IOException: The process cannot access the file 'C:\\Steam\\dwmapi.dll'")]
    [InlineData("HTTP POST /add-source/480")]
    [InlineData("Couldn't reach GitHub — check your connection and try again.")]
    public void Leaves_ordinary_messages_untouched(string message) =>
        LogSanitizer.Sanitize(message).Should().Be(message);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Handles_empty_input(string? text) =>
        LogSanitizer.Sanitize(text).Should().BeEmpty();

    [Fact]
    public void A_null_exception_does_not_throw() =>
        LogSanitizer.Sanitize((Exception?)null).Should().NotBeNullOrEmpty();
}
