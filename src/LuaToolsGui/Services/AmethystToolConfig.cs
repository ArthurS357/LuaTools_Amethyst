using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>
/// The pure half of the "Denuvo Mode (Aliases)" switch: reads and rewrites the one key it owns,
/// <c>[compatibility] denuvo_aliases</c>, in the text of <c>amethysttool.toml</c> — plus the generic
/// <see cref="ReadBool"/> / <see cref="SetBool"/> that carry the user's <c>[shadow]</c> keys across an update.
///
/// <para>
/// <b>Line-level surgery, not a TOML round trip.</b> The file is the user's (and AmethystTool's) config,
/// with comments, ordering and keys this app knows nothing about. Parsing it into a model and serialising
/// it back would drop every comment and reorder the rest, so this touches exactly one line — or adds one
/// line, or one two-line section — and leaves every other byte, line ending included, as it was.
/// </para>
///
/// <para>
/// Lines inside a multi-line string (<c>"""</c> / <c>'''</c>) are never read as headers or keys, so a
/// <c>[compatibility]</c> that only appears inside a string value cannot be mistaken for the table.
/// </para>
/// </summary>
internal static partial class AmethystToolConfig
{
    public const string FileName = "amethysttool.toml";
    public const string Section = "compatibility";
    public const string Key = "denuvo_aliases";

    // Any table / array-of-tables header ends the current section.
    [GeneratedRegex(@"^\s*\[")]
    private static partial Regex AnyHeader();

    /// <summary>
    /// Whether the switch is on in <paramref name="toml"/>. Absent key, absent section or any value other
    /// than <c>true</c> reads as off — off is AmethystTool's own default.
    /// </summary>
    public static bool ReadDenuvoAliases(string toml) => ReadBool(toml, Section, Key, defaultValue: false);

    /// <summary><c>[manifest] failover</c> (engine v1.5.1): provider failover with a circuit breaker. On by
    /// default in the engine, so a config written before v1.5.1 — no such key — reads as on.</summary>
    public static bool ReadManifestFailover(string toml) => ReadBool(toml, "manifest", "failover", defaultValue: true);

    public const string ShadowSection = "shadow";
    public const string ShadowRecordKey = "record";
    public const string ShadowAutoMigrateKey = "auto_migrate";

    /// <summary><c>[shadow] record</c> (engine v1.5.0): the fingerprint recorder. Off by default.</summary>
    public static bool ReadShadowRecord(string toml) =>
        ReadBool(toml, ShadowSection, ShadowRecordKey, defaultValue: false);

    /// <summary><c>[shadow] auto_migrate</c> (engine v1.6.0): runtime pattern migration from the recorded
    /// fingerprints. On by default, so a config written before v1.6.0 — no such key — reads as on.</summary>
    public static bool ReadShadowAutoMigrate(string toml) =>
        ReadBool(toml, ShadowSection, ShadowAutoMigrateKey, defaultValue: true);

    /// <summary>
    /// A boolean key as AmethystTool would read it: <c>[section] key</c>, or <c>section.key</c> at the root.
    /// <paramref name="defaultValue"/> when the key or section is absent or the value is neither
    /// <c>true</c> nor <c>false</c> — the engine's own default is what it falls back to as well.
    /// </summary>
    internal static bool ReadBool(string toml, string section, string key, bool defaultValue) =>
        ReadValue(toml, section, key) switch
        {
            "true" => true,
            "false" => false,
            _ => defaultValue,
        };

    // ── [log] level (1.11.0): the only non-boolean key the app writes ──

    public const string LogSection = "log";
    public const string LogLevelKey = "level";

    /// <summary>The levels the app offers. The engine also accepts warn/error; the selector stays on the
    /// diagnostic side and never quiets the engine below its default.</summary>
    public static readonly IReadOnlyList<string> LogLevels = ["info", "debug", "trace"];

    /// <summary><c>[log] level</c> without quotes, or null when absent.</summary>
    public static string? ReadLogLevel(string toml) =>
        ReadValue(toml, LogSection, LogLevelKey)?.Trim('"', '\'');

    /// <summary><paramref name="toml"/> with <c>[log] level</c> set to <paramref name="level"/>; every other line
    /// unchanged (same rules as <see cref="SetBool"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is not one of <see cref="LogLevels"/>.</exception>
    /// <exception cref="FormatException">The table is defined inline or by root-level dotted keys.</exception>
    internal static string SetLogLevel(string toml, string level)
    {
        if (!LogLevels.Contains(level))
            throw new ArgumentOutOfRangeException(nameof(level), level, $"{FileName}: [log] level must be info, debug or trace.");
        return SetValue(toml, LogSection, LogLevelKey, $"\"{level}\"");
    }

    /// <summary>The raw value of <c>[section] key</c> (or root <c>section.key</c>), trimmed; null when absent.</summary>
    internal static string? ReadValue(string toml, string section, string key)
    {
        ArgumentNullException.ThrowIfNull(toml);

        string s = Regex.Escape(section), k = Regex.Escape(key);
        var header = new Regex($@"^\s*\[\s*{s}\s*\]\s*(#.*)?$");
        var keyLine = new Regex($@"^\s*{k}\s*=\s*(?<value>[^#]*?)\s*(#.*)?$");
        var dotted = new Regex($@"^\s*{s}\s*\.\s*{k}\s*=\s*(?<value>[^#]*?)\s*(#.*)?$");

        bool inSection = false, atRoot = true;
        foreach (var line in ScanLines(SplitLines(toml)))
        {
            if (line.InString) continue;

            if (AnyHeader().IsMatch(line.Text))
            {
                atRoot = false;
                inSection = header.IsMatch(line.Text);
                continue;
            }

            Match m = inSection ? keyLine.Match(line.Text)
                : atRoot ? dotted.Match(line.Text)
                : Match.Empty;
            if (m.Success)
                return m.Groups["value"].Value.Trim();
        }
        return null;
    }

    /// <summary>
    /// <paramref name="toml"/> with <c>[compatibility] denuvo_aliases</c> set to <paramref name="enabled"/>.
    /// Every other line is returned unchanged.
    /// </summary>
    /// <exception cref="FormatException">
    /// The file defines <c>compatibility</c> as an inline table or through root-level dotted keys other than
    /// the one this edits. Adding a <c>[compatibility]</c> header next to that would produce a file
    /// AmethystTool refuses to load, so the edit is refused instead.
    /// </exception>
    public static string SetDenuvoAliases(string toml, bool enabled) => SetBool(toml, Section, Key, enabled);

    /// <summary>
    /// <paramref name="toml"/> with <c>[section] key</c> set to <paramref name="enabled"/>; every other line
    /// unchanged. Same rules as <see cref="SetDenuvoAliases"/>, for any bare-name section and key.
    /// </summary>
    /// <exception cref="FormatException">The section is defined inline or by root-level dotted keys.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="section"/> is not one the app owns. Only
    /// <see cref="Section"/> and <see cref="ShadowSection"/> are written; the engine's <c>cloud</c> and
    /// <c>inject</c> tables (compiled out of a default v1.8.3 build), the <c>update</c> table it no longer reads
    /// and the <c>http</c> timeouts it clamps itself stay as the payload or the user left them, and nothing
    /// else may be added to the engine's config from here.</exception>
    internal static string SetBool(string toml, string section, string key, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(toml);
        if (section is not (Section or ShadowSection))
            throw new ArgumentOutOfRangeException(nameof(section), section, $"{FileName}: the app edits only [{Section}] and [{ShadowSection}].");
        return SetValue(toml, section, key, enabled ? "true" : "false");
    }

    /// <summary>The line-preserving writer behind <see cref="SetBool"/> and <see cref="SetLogLevel"/>. Private: every
    /// caller checks which section and value it may write first.</summary>
    private static string SetValue(string toml, string section, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(toml);
        string s = Regex.Escape(section), k = Regex.Escape(key);
        // [section] — a plain table header, NOT [[section]] (array of tables). Trailing comment allowed.
        var sectionHeader = new Regex($@"^\s*\[\s*{s}\s*\]\s*(#.*)?$");
        // key = <value>  [# comment] — the value group stops before a comment.
        var keyLineRx = new Regex($@"^(?<lead>\s*{k}\s*=\s*)(?<value>[^#]*?)(?<tail>\s*(#.*)?)$");
        // section.key = ... written as a dotted key at the root, before any header.
        var dottedKeyLine = new Regex($@"^(?<lead>\s*{s}\s*\.\s*{k}\s*=\s*)(?<value>[^#]*?)(?<tail>\s*(#.*)?)$");
        // section = { ... } or any other root-level section.* key: the table is defined inline or implicitly,
        // and adding a [section] header next to it would make the file invalid TOML.
        var rootDefinition = new Regex($@"^\s*{s}\s*[.=]");

        string newline = toml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(toml);
        var scanned = ScanLines(lines).ToList();

        int header = -1, sectionEnd = lines.Count;
        bool atRoot = true, edited = false, rootDefinesTable = false;

        for (int i = 0; i < scanned.Count; i++)
        {
            var line = scanned[i];
            if (line.InString) continue;

            if (AnyHeader().IsMatch(line.Text))
            {
                atRoot = false;
                if (header >= 0 && sectionEnd == lines.Count) sectionEnd = i;
                if (header < 0 && sectionHeader.IsMatch(line.Text)) header = i;
                continue;
            }

            if (atRoot)
            {
                if (dottedKeyLine.Match(line.Text) is { Success: true } dotted)
                {
                    lines[i] = Replace(dotted, value);
                    edited = true;
                }
                else if (rootDefinition.IsMatch(line.Text))
                {
                    rootDefinesTable = true;
                }
                continue;
            }

            // Inside [section] only. Every matching line is set, so a file that (invalidly) repeats the
            // key cannot end up saying both things.
            if (header >= 0 && sectionEnd == lines.Count && keyLineRx.Match(line.Text) is { Success: true } m)
            {
                lines[i] = Replace(m, value);
                edited = true;
            }
        }

        if (edited) return Join(lines, newline);

        if (rootDefinesTable)
            throw new FormatException(
                $"{FileName} defines '{section}' outside a [{section}] header; edit it by hand.");

        string keyLine = $"{key} = {value}";

        if (header >= 0)
        {
            // After the section's last non-blank line, so the blank line that separates it from the next
            // header stays where it was.
            int insertAt = sectionEnd;
            while (insertAt - 1 > header && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;
            lines.Insert(insertAt, keyLine);
            return Join(lines, newline);
        }

        // No section anywhere: append one, separated by a blank line from whatever came before.
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count > 0) lines.Add("");
        lines.Add($"[{section}]");
        lines.Add(keyLine);
        lines.Add(""); // trailing newline
        return Join(lines, newline);
    }

    private static string Replace(Match m, string value) =>
        m.Groups["lead"].Value + value + m.Groups["tail"].Value;

    /// <summary>Lines without their terminators; <see cref="Join"/> puts back the file's own style.</summary>
    private static List<string> SplitLines(string text) =>
        [.. text.Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l)];

    private static string Join(List<string> lines, string newline) => string.Join(newline, lines);

    private readonly record struct ScannedLine(string Text, bool InString);

    /// <summary>
    /// Marks each line that starts inside a multi-line string. A line that OPENS one is still a real line
    /// (its key is real); only the lines after it, up to and including the closing one, are string content.
    /// </summary>
    private static IEnumerable<ScannedLine> ScanLines(List<string> lines)
    {
        string? open = null; // the delimiter of the multi-line string we are inside, if any
        foreach (string text in lines)
        {
            bool startsInString = open is not null;
            int pos = 0;
            while (true)
            {
                if (open is not null)
                {
                    int close = text.IndexOf(open, pos, StringComparison.Ordinal);
                    if (close < 0) break;
                    pos = close + 3;
                    open = null;
                    continue;
                }

                int basic = text.IndexOf("\"\"\"", pos, StringComparison.Ordinal);
                int literal = text.IndexOf("'''", pos, StringComparison.Ordinal);
                int hash = text.IndexOf('#', pos);
                int next = MinNonNegative(basic, literal);
                if (next < 0 || (hash >= 0 && hash < next)) break; // nothing opens, or it is in a comment

                open = next == basic ? "\"\"\"" : "'''";
                pos = next + 3;
            }
            yield return new ScannedLine(text, startsInString);
        }
    }

    private static int MinNonNegative(int a, int b) =>
        a < 0 ? b : b < 0 ? a : Math.Min(a, b);
}
