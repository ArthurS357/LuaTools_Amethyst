using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>
/// Strips credentials out of text that is about to be written to a log file.
///
/// <para>
/// The crash log records <c>Exception.ToString()</c>, and some exception messages in this app are built
/// from raw HTTP response bodies — <c>AuthService</c> throws
/// <c>$"Token exchange failed ({code}): {body}"</c>, where <c>body</c> is Supabase's token response and
/// therefore contains a live access token and refresh token. Written verbatim, a single failed sign-in
/// would leave working credentials sitting in a plain-text file in the user's roaming profile.
/// </para>
///
/// <para>
/// This is a redaction pass, not an encoder: it is deliberately eager, and losing some diagnostic detail
/// is the correct trade. Patterns are matched case-insensitively with a bounded timeout so a pathological
/// input cannot turn the crash logger itself into a hang.
/// </para>
/// </summary>
internal static partial class LogSanitizer
{
    public const string Redacted = "[REDACTED]";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>JSON/query fields that carry a secret, e.g. <c>"access_token":"ey…"</c> or
    /// <c>?api_key=smm_…</c>. The value is replaced, the field name is kept so the log still shows what
    /// happened.</summary>
    [GeneratedRegex(
        """(?<field>"decryptionkey"\s+"|"?(?:access_token|refresh_token|id_token|provider_token|provider_refresh_token|token_hash|code_verifier|auth_code|api_key|apikey|password|client_secret|authorization|x-luatools-token|decryptionkey)"?\s*[:=]\s*"?)(?<value>[^"'\s,&}]+)""",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex SecretFieldRegex();

    /// <summary>Bare JWTs (Supabase access tokens, the Supabase anon key). Three base64url segments.</summary>
    [GeneratedRegex(
        @"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\b",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex JwtRegex();

    /// <summary>
    /// Hubcap API keys: a short prefix, an underscore, then a long hex run.
    ///
    /// <para>
    /// Matches the shape <c>HubcapService.IsValidKeyFormat</c> accepts rather than the literal <c>smm_</c>
    /// of today's keys. The two have to move together: a key the app is willing to send is a key that can
    /// reach a log, so a prefix change on Hubcap's side that the validator now tolerates must not be one
    /// this pattern walks straight past.
    /// </para>
    ///
    /// <para>
    /// The underscore is what keeps this from being reckless — a BARE hex run is deliberately NOT matched,
    /// because the app logs SHA-256 digests routinely and redacting every one of them would gut the
    /// download-integrity diagnostics for no gain. The cost runs the other way: an unrelated
    /// <c>prefix_hex</c> token in a log gets redacted too. That is the correct direction to be wrong in.
    /// </para>
    ///
    /// <para>
    /// The one exemption is a depot manifest's file name (<c>731_7617088375292372759.manifest</c>), which has
    /// the same shape and is what a failed backup or install needs to say: digits on both sides, no longer than
    /// a depot id and a manifest gid, with the extension right there.
    /// </para>
    /// </summary>
    [GeneratedRegex(@"\b(?![0-9]{1,10}_[0-9]{1,20}\.manifest\b)[a-z0-9]{2,16}_[0-9a-fA-F]{16,}\b", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex HubcapKeyRegex();

    /// <summary>An <c>Authorization: Bearer …</c> header value.</summary>
    [GeneratedRegex(@"\bBearer\s+[^\s""',;}]+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex BearerRegex();

    /// <summary>A <c>Cookie:</c> / <c>Set-Cookie:</c> header or <c>cookie=</c> field: the whole rest of the line
    /// goes, because a cookie string is a list of <c>name=value;</c> pairs any of which can be a session.</summary>
    [GeneratedRegex(@"\b(?<field>(?:set-)?cookies?""?\s*[:=]\s*)[^\r\n]+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex CookieRegex();

    // ── Shapes the engine's own logs use (Debug builds, and v1.8.x INFO lines) ──

    /// <summary>A raw <c>amethysttool://</c> / <c>opensteamtool://</c> URI: it carries a redeemable code.</summary>
    [GeneratedRegex(@"\b(?<field>(?:amethysttool|opensteamtool)://)[^\s'""]+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex EngineUriRegex();

    /// <summary>A hex dump line (<c>0000: 9a 3f …</c>, spdlog's <c>to_hex</c>): how a depot key reaches a log.</summary>
    [GeneratedRegex(@"(?<field>\b[0-9a-fA-F]{4,8}:[ \t]+)(?:[0-9a-fA-F]{2}\b[ \t]*){4,}", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex HexDumpRegex();

    /// <summary>Escaped bytes, <c>\xAA\xBB…</c> (or JSON-escaped <c>\\xAA</c>).</summary>
    [GeneratedRegex(@"(?:\\{1,2}x[0-9a-fA-F]{2}){4,}", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex EscapedBytesRegex();

    /// <summary>A decimal access token next to the word that names it, or as <c>addtoken</c>'s second argument.</summary>
    [GeneratedRegex(
        """(?<field>\baddtoken\s*\(\s*[0-9]+\s*,\s*["']?|\b\w*token\b["']?\s*[:=]?\s*["']?)[0-9]{6,20}\b""",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex DecimalTokenRegex();

    /// <summary>A CD key: groups of five (<c>AAAAA-BBBBB-CCCCC</c>), or the engine's synthesised four by four.</summary>
    [GeneratedRegex(@"\b(?:[A-Z0-9]{5}(?:-[A-Z0-9]{5}){2,4}|[A-Z0-9]{4}(?:-[A-Z0-9]{4}){3})\b", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CdKeyRegex();

    /// <summary>The engine's <c>LegacyKey: … key '…'</c> line: a key the user set can have any shape.</summary>
    [GeneratedRegex(@"(?<field>\bLegacyKey:[^\r\n]*\bkey ')[^'\r\n]+", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex LegacyKeyRegex();

    /// <summary>Redact anything that looks like a credential. Never throws — a sanitizer that can fail is
    /// worse than useless, because it fails exactly when something is already going wrong.</summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

        try
        {
            string result = text;
            result = JwtRegex().Replace(result, Redacted);
            result = HubcapKeyRegex().Replace(result, Redacted);
            result = BearerRegex().Replace(result, "Bearer " + Redacted);
            result = SecretFieldRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = CookieRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = EngineUriRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = HexDumpRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = EscapedBytesRegex().Replace(result, Redacted);
            result = DecimalTokenRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = LegacyKeyRegex().Replace(result, m => m.Groups["field"].Value + Redacted);
            result = CdKeyRegex().Replace(result, Redacted);
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            // Pathological input. Drop the text entirely rather than risk emitting an unredacted secret.
            return "[REDACTED: sanitiser timed out]";
        }
    }

    /// <summary>Like <see cref="Sanitize(string?)"/>, and also hides the Windows user-profile folder
    /// (<c>C:\Users\&lt;name&gt;</c> → <c>%USERPROFILE%</c>) so a log shared for support does not name the user.</summary>
    public static string SanitizePath(string? text)
    {
        string result = Sanitize(text);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        if (profile.Length == 0) return result;
        // Three spellings of the same folder: as Windows prints it, JSON-escaped, and with forward slashes (URIs).
        foreach (string form in new[] { profile, profile.Replace(@"\", @"\\"), profile.Replace('\\', '/') })
            result = result.Replace(form, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>Sanitize an exception for logging, including its full chain of inner exceptions.</summary>
    public static string Sanitize(Exception? ex) =>
        ex is null ? "(no exception)" : Sanitize(ex.ToString());
}
