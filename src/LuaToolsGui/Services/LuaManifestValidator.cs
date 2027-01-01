using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>Outcome of screening a manifest lua before it is installed.</summary>
/// <param name="Rejected">True when the file must not be installed.</param>
/// <param name="Reason">Why it was rejected (null when accepted).</param>
/// <param name="UnrecognizedLines">Lines that are neither blank, a comment, nor a known manifest call, plus keyed
/// <c>addappid</c> lines whose key is not 64 hex digits (the engine drops that key).
/// Not a rejection on its own — just something worth recording.</param>
internal readonly record struct LuaScreenResult(bool Rejected, string? Reason, int UnrecognizedLines)
{
    public static LuaScreenResult Accept(int unrecognized) => new(false, null, unrecognized);
    public static LuaScreenResult Reject(string reason) => new(true, reason, 0);
}

/// <summary>
/// Screens a manifest <c>.lua</c> before LuaTools writes it into Steam's <c>config\stplug-in</c>.
///
/// <para>
/// These files are not inert data. The unlocker (SteamTools / OpenSteamTool) interprets them <b>inside
/// steam.exe</b>, so their contents are code running in the Steam process. They arrive from the lua.tools
/// API, from Hubcap, from a zip, and from files the user drags onto the window — and nothing checked what
/// was in them.
/// </para>
///
/// <para>
/// The screen is deliberately asymmetric, because a false positive here breaks legitimate installs while a
/// false negative only fails to catch an unusual attack:
/// </para>
/// <list type="bullet">
///   <item>A small denylist of constructs with no business in a manifest — process execution, file and
///   network I/O, dynamic code loading — <b>rejects</b> the file.</item>
///   <item>Anything else that isn't a recognised manifest call is merely <b>counted and logged</b>. New
///   legitimate directives keep working without a code change.</item>
/// </list>
/// </summary>
internal static partial class LuaManifestValidator
{
    /// <summary>Calls that let a manifest escape being a manifest. Matched as whole identifiers so a hex
    /// blob or an appid can't trip them.</summary>
    private static readonly string[] ForbiddenCalls =
    [
        "os.execute", "os.remove", "os.rename", "os.exit", "os.tmpname", "os.getenv",
        "io.open", "io.popen", "io.write", "io.lines", "io.read", "io.output", "io.input",
        "loadstring", "loadfile", "dofile", "require", "rawset", "rawget", "setmetatable", "getmetatable",
        "package.loadlib", "package.cpath", "package.path",
        "debug.getinfo", "debug.sethook", "debug.setupvalue",
        "collectgarbage", "xpcall", "_G", "_ENV", "getfenv", "setfenv",
        // AmethystTool v1.8.1 gives these only to stplug-in\manifest.lua, the user's own file, which this app
        // never writes (every install is <appid>.lua). A pack that names them is either written for an older
        // engine that let every lua reach the network, or is trying to register a manifest-code callback
        // (ignored outside manifest.lua since v1.8.1). Neither belongs in a manifest this app installs.
        // A denylist, not a sandbox: a name built at run time (_G/_ENV are refused for that reason) is the engine's to stop.
        "http_get", "http_post", "fetch_manifest_code", "fetch_manifest_code_ex",
        // v1.8.3 refuses a metatable with these (a finalizer or close handler ran outside the CPU budget).
        // setmetatable is already refused above; naming them gives the reason even for a table built elsewhere.
        "__gc", "__close",
    ];

    /// <summary>Any index into a library the AmethystTool sandbox (v1.8.0 and later) does not open (<c>os</c>, <c>io</c>,
    /// <c>package</c>, <c>debug</c>), and the loaders it nils out, called without parentheses
    /// (<c>load"x"</c>, <c>load[[x]]</c>). The denylist above names the dangerous members; this catches the rest
    /// (<c>os.time</c>, <c>io.close</c>, <c>package.loaded</c>), which fail in the engine anyway. A name that only ends
    /// in one (<c>studio.opened</c>, <c>myio.x</c>) does not match.</summary>
    [GeneratedRegex(
        @"(?<![\w:])(?:(?<lib>os|io|package|debug)\s*[.\[]|(?<fn>load)\s*[""'\[{])",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex RemovedApiRegex();

    /// <summary>The directives a real manifest lua is made of.</summary>
    [GeneratedRegex(
        @"^\s*(addappid|setManifestid|adddlc|addlicense|adddepot|addtoken|seteticketurl)\s*\(",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex KnownDirectiveRegex();

    /// <summary>A keyed <c>addappid(id, n, "key")</c> whose key is not exactly 64 hex digits. AmethystTool v1.8.3
    /// ignores such a key and adds the depot without it, so the line is counted as unrecognised (logged), not
    /// rejected: the rest of the manifest still works.
    /// ponytail: sees only a quoted literal key in the line's first call; a [[long]] or concatenated key goes
    /// uncounted (log only, never a rejection). Parse the call if a real manifest ever writes one that way.</summary>
    [GeneratedRegex(
        @"^\s*addappid\s*\(\s*\d+\s*,\s*\d+\s*,\s*(?<q>[""'])(?![0-9a-fA-F]{64}\k<q>)",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex MalformedKeyRegex();

    /// <summary>Bare `load(` / `pcall(` style dynamic execution, as a whole word.</summary>
    [GeneratedRegex(@"\b(load|pcall|xpcall|dofile)\s*\(", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex DynamicLoadRegex();

    /// <summary>A library the sandbox does not open, or the <c>load</c> it nils out, named on its own rather than
    /// indexed: <c>local o = os</c> then <c>o.execute(...)</c> never spells <c>os.</c>. Case-sensitive, like Lua
    /// (<c>OS</c> is some other variable); a field or method of that name (<c>t.os</c>, <c>t:load</c>) is not it.
    /// Run on the view with strings emptied, so a title or URL saying "os" is not a reference.</summary>
    [GeneratedRegex(@"(?<![\w.:])(?<lib>os|io|package|debug|load)\b", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex BareLibraryRegex();

    /// <summary>AmethystTool v1.8.7 gives this one only to manifest.lua. Any case, as there; any use of the name,
    /// since calling it through an alias fails too.</summary>
    [GeneratedRegex(@"(?<![\w.:])seteticketurl\b", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex EticketUrlRegex();

    /// <summary><see cref="Screen"/> plus the rules that depend on which file this is, for the compatibility
    /// check. The install screen does not use it: there the directive is still a known one.</summary>
    public static LuaScreenResult ScreenForEngine(string lua, string path)
    {
        var screen = Screen(lua);
        if (screen.Rejected || Path.GetFileName(path).Equals("manifest.lua", StringComparison.OrdinalIgnoreCase))
            return screen;
        // Screen accepted the file, so Strip and the regexes already coped with it.
        return EticketUrlRegex().IsMatch(Strip(lua, blankStrings: true))
            ? LuaScreenResult.Reject("uses 'seteticketurl', which AmethystTool only allows in manifest.lua")
            : screen;
    }

    /// <summary>Screen lua source. Never throws — a screening failure must not become an install crash.</summary>
    public static LuaScreenResult Screen(string lua)
    {
        if (string.IsNullOrWhiteSpace(lua)) return LuaScreenResult.Accept(0);

        int unrecognized = 0;

        try
        {
            // Both views have the comments removed (a denylisted name in one is inert, and flagging it would
            // reject files over their own documentation). `code` keeps string contents: FixAnalyzer's
            // deobfuscator joins "os" .. ".execute" into one literal, so the names must still be found inside
            // one. `blank` empties them, for the library regex, so a URL or a title is not an `io.` or `os.`.
            string code = Strip(lua, blankStrings: false);
            string blank = Strip(lua, blankStrings: true);
            string[] codeLines = code.Split('\n');
            string[] blankLines = blank.Split('\n');
            for (int i = 0; i < codeLines.Length; i++)
            {
                string line = codeLines[i].Trim();
                if (line.Length == 0) continue;

                foreach (string forbidden in ForbiddenCalls)
                {
                    if (ContainsIdentifier(line, forbidden))
                        return LuaScreenResult.Reject(
                            $"contains '{forbidden}', which a Steam manifest never needs");
                }

                if (DynamicLoadRegex().IsMatch(line))
                    return LuaScreenResult.Reject("contains dynamic code loading");

                if (RemovedApiRegex().Match(blankLines[i].Trim()) is { Success: true } removed)
                    return LuaScreenResult.Reject(
                        $"uses '{(removed.Groups["lib"].Success ? removed.Groups["lib"].Value : removed.Groups["fn"].Value)}', " +
                        "which the AmethystTool sandbox removed");

                if (!KnownDirectiveRegex().IsMatch(line) || MalformedKeyRegex().IsMatch(line)) unrecognized++;
            }

            // The same rules over the whole text: Lua lets a line break sit between `os` and `.execute`, or
            // between `load` and `(`, which no single line shows. Then a library named on its own (an alias).
            if (DynamicLoadRegex().IsMatch(code))
                return LuaScreenResult.Reject("contains dynamic code loading");
            Match lib = RemovedApiRegex().Match(blank);
            if (!lib.Success) lib = BareLibraryRegex().Match(blank);
            if (lib.Success)
                return LuaScreenResult.Reject(
                    $"uses '{(lib.Groups["lib"].Success ? lib.Groups["lib"].Value : lib.Groups["fn"].Value)}', " +
                    "which the AmethystTool sandbox removed");
        }
        catch (RegexMatchTimeoutException)
        {
            return LuaScreenResult.Reject("could not be screened (pathological content)");
        }

        return LuaScreenResult.Accept(unrecognized);
    }

    /// <summary>
    /// The code of <paramref name="lua"/> as the interpreter would see it: <c>--</c> line comments and
    /// <c>--[==[ ]==]</c> block comments removed and, with <paramref name="blankStrings"/>, the contents of
    /// <c>"…"</c>, <c>'…'</c> and <c>[[…]]</c> strings emptied (the quotes stay, so <c>load"x"</c> still reads as
    /// a call). Both views keep the same line breaks, so line N of one is line N of the other. A <c>--</c> inside a string is not a
    /// comment and a block comment can end mid-line, which cutting at the first <c>--</c> got wrong:
    /// <c>--[[x]] http_get(u)</c> hid a live call. An unterminated string ends at its line, and an unterminated
    /// block comment runs to the end, as in the engine. Line breaks are kept. Inside a quoted string a backslash
    /// before a line break (<c>\&lt;CR&gt;&lt;LF&gt;</c> included) and <c>\z</c> (which skips the whitespace and line
    /// breaks after it) continue the string, as in Lua: ending the string at that line made a quote on the next
    /// line read as an opening one, which hid the code after it.
    /// </summary>
    internal static string Strip(string lua, bool blankStrings)
    {
        var sb = new StringBuilder(lua.Length);
        int i = 0, n = lua.Length;
        while (i < n)
        {
            char c = lua[i];
            if (c == '-' && i + 1 < n && lua[i + 1] == '-')
            {
                i += 2;
                if (LongBracketLevel(lua, i) is var level and >= 0)
                {
                    int stop = SkipLongBracket(lua, i, level);
                    // A comment is whitespace to Lua: without the space, do--[[x]]http_get() read as "dohttp_get".
                    sb.Append(' ');
                    AppendBreaks(sb, lua, i, stop);
                    i = stop;
                }
                else
                    while (i < n && lua[i] != '\n') i++;
            }
            else if (c is '"' or '\'')
            {
                sb.Append(c);
                i++;
                while (i < n && lua[i] != c && lua[i] != '\n')
                {
                    int len = lua[i] == '\\' && i + 1 < n ? EscapeLength(lua, i) : 1;
                    for (int k = i; k < i + len; k++)
                        if (!blankStrings || lua[k] == '\n') sb.Append(lua[k]);
                    i += len;
                }
                if (i < n && lua[i] == c) { sb.Append(c); i++; }
            }
            else if (c == '[' && LongBracketLevel(lua, i) is var open and >= 0)
            {
                int stop = SkipLongBracket(lua, i, open);
                if (blankStrings)
                {
                    sb.Append("\"\"");
                    AppendBreaks(sb, lua, i, stop);
                }
                else
                {
                    sb.Append(lua, i, stop - i);
                }
                i = stop;
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    /// <summary>How many characters the escape whose backslash is at <paramref name="at"/> spans: the backslash
    /// and one more, plus the second half of a two-character line break (<c>\r\n</c> or <c>\n\r</c>), or
    /// <c>\z</c> plus all the whitespace after it.</summary>
    private static int EscapeLength(string s, int at)
    {
        char next = s[at + 1];
        if (next is '\r' or '\n')
            return at + 2 < s.Length && s[at + 2] is '\r' or '\n' && s[at + 2] != next ? 3 : 2;
        if (next != 'z') return 2;
        int j = at + 2;
        while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
        return j - at;
    }

    /// <summary>The level (number of <c>=</c>) of a long bracket opening at <paramref name="at"/>
    /// (<c>[[</c>, <c>[=[</c>…), or -1.</summary>
    private static int LongBracketLevel(string s, int at)
    {
        if (at >= s.Length || s[at] != '[') return -1;
        int j = at + 1;
        while (j < s.Length && s[j] == '=') j++;
        return j < s.Length && s[j] == '[' ? j - at - 1 : -1;
    }

    /// <summary>Index just past the closing bracket of the long bracket opening at <paramref name="at"/>, or the
    /// end of the text.</summary>
    private static int SkipLongBracket(string s, int at, int level)
    {
        string close = "]" + new string('=', level) + "]";
        int end = s.IndexOf(close, at + level + 2, StringComparison.Ordinal);
        return end < 0 ? s.Length : end + close.Length;
    }

    /// <summary>Only the line breaks of <c>s[from..to]</c>, so what replaces it keeps the line numbers.</summary>
    private static void AppendBreaks(StringBuilder sb, string s, int from, int to)
    {
        for (int k = from; k < to; k++)
            if (s[k] == '\n') sb.Append('\n');
    }

    /// <summary>Case-insensitive match of <paramref name="identifier"/> as a whole token, so
    /// <c>"io.open"</c> does not match inside <c>"studio.opened"</c>.</summary>
    private static bool ContainsIdentifier(string line, string identifier)
    {
        int from = 0;
        while (true)
        {
            int at = line.IndexOf(identifier, from, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;

            char before = at == 0 ? ' ' : line[at - 1];
            int afterIndex = at + identifier.Length;
            char after = afterIndex >= line.Length ? ' ' : line[afterIndex];

            if (!IsIdentifierChar(before) && !IsIdentifierChar(after)) return true;
            from = at + 1;
        }
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
