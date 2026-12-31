using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

public enum ActivityCategory { Backups, Installs, Removals, Health, Errors }

public sealed record ActivityEntry(DateTime When, ActivityCategory Category, string Message);

/// <summary>
/// The Activity Center's timeline, read back from the app's own log (<see cref="AppLog"/>), current file and
/// the rotated <c>.1</c>. There is no second event store: what the log recorded is what the timeline shows, and
/// a line nobody would call an event (bridge HTTP traffic, queue chatter) is left out. Read-only and offline.
/// </summary>
public static partial class ActivityLog
{
    [GeneratedRegex(@"^\[(?<when>\d{4}-\d{2}-\d{2} \d{2}[:.]\d{2}[:.]\d{2}\.\d{3})\] (?<msg>.+)$")]
    private static partial Regex LineRegex();

    /// <summary>The dotted form is what earlier builds wrote under "da", "fi" and "id"; it stays on disk as is.</summary>
    private static readonly string[] StampFormats = ["yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH.mm.ss.fff"];

    /// <summary>"failed", "refused" or "threw" as an outcome, not as an empty counter ("0 failed, 6 without ...").
    /// Only a lone 0 is excluded: "12345 failed" (an appid) and "2 failed" (a batch with failures) are errors.</summary>
    [GeneratedRegex(@"^WARN\b|(?<!\b0 )\b(?:failed|refused|REFUSED|threw)\b|\bcould not\b", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorRegex();

    private static readonly (string Prefix, ActivityCategory Category)[] Prefixes =
    [
        ("manifest backup", ActivityCategory.Backups),
        ("save backup", ActivityCategory.Backups),
        ("snapshot before", ActivityCategory.Backups),
        ("backup cleanup", ActivityCategory.Backups),
        ("install:", ActivityCategory.Installs),
        ("manifest-install", ActivityCategory.Installs),
        ("vault browser", ActivityCategory.Installs),
        ("fix apply", ActivityCategory.Installs),
        ("lua screen", ActivityCategory.Installs),
        ("remove:", ActivityCategory.Removals),
        ("cleanup:", ActivityCategory.Removals),
        ("fix revert", ActivityCategory.Removals),
        ("health-scan", ActivityCategory.Health),
        ("amethysttool", ActivityCategory.Health),
        ("sandbox check", ActivityCategory.Health),
    ];

    /// <summary>The newest <paramref name="max"/> events, newest first.</summary>
    public static IReadOnlyList<ActivityEntry> Read(string logPath, int max = 300)
    {
        var entries = new List<ActivityEntry>();
        foreach (string path in new[] { logPath + ".1", logPath })
            foreach (string line in ReadLines(path))
                if (Classify(line) is { } entry) entries.Add(entry);
        entries.Reverse();
        return entries.Count > max ? entries.GetRange(0, max) : entries;
    }

    /// <summary>One log line as an event, or null when it is not one the timeline shows.</summary>
    public static ActivityEntry? Classify(string line)
    {
        var m = LineRegex().Match(line);
        if (!m.Success
            || !DateTime.TryParseExact(m.Groups["when"].Value, StampFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var when))
            return null;

        string msg = m.Groups["msg"].Value.Trim();
        if (ErrorRegex().IsMatch(msg)) return new ActivityEntry(when, ActivityCategory.Errors, msg);
        foreach (var (prefix, category) in Prefixes)
            if (msg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return new ActivityEntry(when, category, msg);
        return null;
    }

    /// <summary>Lines of a log the app may be appending to right now; a missing or locked file is no lines.</summary>
    internal static IEnumerable<string> ReadLines(string path)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return [];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'));
    }
}

/// <summary>
/// The "Export diagnostics" file: a short header and the log tail, every line through
/// <see cref="LogSanitizer.SanitizePath"/> (profile folder, JWTs, Hubcap keys, bearer and cookie values,
/// DecryptionKey fields) plus this run's local bridge token. Written next to the log, never sent anywhere.
/// </summary>
public static class DiagnosticReport
{
    public const int TailLines = 2000;

    public static string Build(string version, IEnumerable<string> logLines, DateTime now)
    {
        var sb = new StringBuilder();
        sb.AppendLine("LuaTools Amethyst diagnostic report");
        sb.AppendLine($"Version: {version}");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Generated: {now:yyyy-MM-dd HH:mm:ss}"));
        sb.AppendLine($"OS: {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})");
        sb.AppendLine($"Runtime: .NET {Environment.Version}");
        sb.AppendLine();
        sb.AppendLine($"--- Log (last {TailLines} lines) ---");
        foreach (string line in logLines.TakeLast(TailLines)) sb.AppendLine(line);
        return Sanitize(sb.ToString());
    }

    internal static string Sanitize(string text)
    {
        string result = LogSanitizer.SanitizePath(text);
        string token = HttpServerService.SessionToken;
        return token.Length == 0 ? result : result.Replace(token, LogSanitizer.Redacted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Write the report under <paramref name="folder"/> and return its path.</summary>
    public static string Write(string folder, string logPath, string version, DateTime now)
    {
        Directory.CreateDirectory(folder);
        var lines = ActivityLog.ReadLines(logPath + ".1").Concat(ActivityLog.ReadLines(logPath));
        string stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"luatools-diagnostic-{stamp}.txt");
        AtomicFile.WriteAllText(path, Build(version, lines, now));
        return path;
    }
}
