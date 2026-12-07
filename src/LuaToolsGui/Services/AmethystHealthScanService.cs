using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LuaToolsGui.Models;

namespace LuaToolsGui.Services;

/// <summary>Overall outcome of a local AmethystTool × Steam health scan.</summary>
public enum HealthOverallStatus
{
    Healthy,
    SteamUpdated,
    Attention,
    Critical,
}

/// <summary>Result state of an individual health check.</summary>
public enum HealthCheckState
{
    Healthy,
    Warning,
    Critical,
}

/// <summary>What triggered a health scan run.</summary>
public enum HealthScanTrigger
{
    Startup,
    Manual,
}

/// <summary>Local fingerprint of a Steam binary read without locking or modifying Steam.</summary>
public sealed record SteamBinaryFingerprint(
    string FileName,
    string? FileVersion,
    string? Sha256,
    long FileSizeBytes,
    DateTimeOffset LastWriteUtc);

/// <summary>Persisted local baseline for the last known-good Steam build.</summary>
public sealed record HealthBaseline(
    int SchemaVersion,
    DateTimeOffset RecordedAtUtc,
    string? SteamPath,
    SteamBinaryFingerprint? SteamExe,
    SteamBinaryFingerprint? SteamClient64,
    string? EngineTag)
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>Single check row displayed in the health scan completion pop-up.</summary>
public sealed record HealthCheckItem(
    string Key,
    HealthCheckState State,
    string Title,
    string Summary,
    string? Detail = null);

/// <summary>Result of inspecting recent AmethystTool logs for hook/signature/sandbox issues.</summary>
public sealed record HealthLogAnalysis(
    int FilesScanned,
    int CriticalCount,
    int SandboxBlockCount,
    string? FirstExcerpt);

/// <summary>Complete report produced by <see cref="AmethystHealthScanService"/>.</summary>
public sealed record AmethystHealthReport(
    HealthOverallStatus OverallStatus,
    DateTimeOffset ScannedAt,
    bool IsBaselineFirstRun,
    bool SteamUpdated,
    string? PreviousSteamVersion,
    string? CurrentSteamVersion,
    HealthCheckItem SteamCheck,
    HealthCheckItem EngineCheck,
    HealthCheckItem LogsCheck,
    bool CanReinstallEngine,
    bool CanAcceptSteamBaseline);

/// <summary>
/// Pure rule determining when the completion pop-up opens automatically or on demand.
/// </summary>
public static class HealthScanPopupPolicy
{
    public static bool ShouldShowPopup(
        HealthScanTrigger trigger,
        HealthOverallStatus status,
        bool showPopupWhenHealthyOnStartup) =>
        trigger == HealthScanTrigger.Manual
        || status != HealthOverallStatus.Healthy
        || showPopupWhenHealthyOnStartup;
}

/// <summary>
/// Pure comparison helpers for Steam binary fingerprints and display version formatting.
/// </summary>
internal static class AmethystHealthBaselineComparison
{
    public static bool HasChanged(SteamBinaryFingerprint? baseline, SteamBinaryFingerprint? current)
    {
        if (baseline is null || current is null)
            return baseline is not null || current is not null;

        if (!string.IsNullOrWhiteSpace(baseline.Sha256) && !string.IsNullOrWhiteSpace(current.Sha256))
            return !string.Equals(baseline.Sha256, current.Sha256, StringComparison.OrdinalIgnoreCase);

        return !string.Equals(baseline.FileVersion, current.FileVersion, StringComparison.OrdinalIgnoreCase)
               || baseline.FileSizeBytes != current.FileSizeBytes
               || baseline.LastWriteUtc != current.LastWriteUtc;
    }

    public static bool PathsMatch(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        return string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase);
    }

    public static (string Previous, string Current) FormatVersionTransition(
        SteamBinaryFingerprint? prevClient,
        SteamBinaryFingerprint? prevExe,
        SteamBinaryFingerprint? currClient,
        SteamBinaryFingerprint? currExe)
    {
        bool clientChanged = HasChanged(prevClient, currClient);
        bool exeChanged = HasChanged(prevExe, currExe);

        if (!clientChanged && exeChanged)
        {
            string p = $"steam.exe {FormatBuildLabel(null, prevExe, includeShortHash: true)}";
            string c = $"steam.exe {FormatBuildLabel(null, currExe, includeShortHash: true)}";
            return (p, c);
        }

        string prev = FormatBuildLabel(prevClient, prevExe);
        string curr = FormatBuildLabel(currClient, currExe);
        if (!string.Equals(prev, curr, StringComparison.OrdinalIgnoreCase))
            return (prev, curr);

        string prevWithHash = FormatBuildLabel(prevClient, prevExe, includeShortHash: true);
        string currWithHash = FormatBuildLabel(currClient, currExe, includeShortHash: true);
        return (prevWithHash, currWithHash);
    }

    public static string FormatBuildLabel(
        SteamBinaryFingerprint? client,
        SteamBinaryFingerprint? exe,
        bool includeShortHash = false)
    {
        SteamBinaryFingerprint? primary = client ?? exe;
        if (primary is null)
            return "unknown";

        string? version = !string.IsNullOrWhiteSpace(client?.FileVersion)
            ? client.FileVersion
            : exe?.FileVersion;
        string? shortHash = ShortHash(client?.Sha256 ?? exe?.Sha256);

        if (!string.IsNullOrWhiteSpace(version))
        {
            return includeShortHash && shortHash is not null
                ? $"{version} ({shortHash})"
                : version;
        }

        return shortHash is not null
            ? $"sha256:{shortHash}"
            : $"{primary.FileSizeBytes}B";
    }

    internal static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static string? ShortHash(string? sha256) =>
        !string.IsNullOrWhiteSpace(sha256) && sha256.Length >= 8 ? sha256[..8] : sha256;
}

/// <summary>
/// Pure analyzer for AmethystTool spdlog output. Parses spdlog levels from the line header,
/// slices strictly to the latest engine session, ignores informational/debug lines and known
/// benign warnings, and detects critical hook/signature failures or Lua sandbox violations.
/// </summary>
internal static partial class AmethystHealthLogAnalyzer
{
    private const int FallbackTailLineCount = 200;
    private const int MaxExcerptLength = 180;
    private const int RegexTimeoutMs = 250;

    [GeneratedRegex(
        @"^\s*(?:\[\d{4}-\d{2}-\d{2}[^\]]*\]\s*)?\[(?<lvl>trace|debug|info|warning|warn|error|err|critical|fatal)\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex SpdlogHeaderLevelRegex();

    [GeneratedRegex(
        @"^(?:FATAL|CRITICAL|ERROR)(?:\s*[:\]\-]|$)",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex LeadingPlainErrorRegex();

    [GeneratedRegex(
        @"^\s*\[(?<ts>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:\.\d{1,3})?)\]",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex LineTimestampRegex();

    [GeneratedRegex(
        @"\bsandbox\b.*\b(?:block(?:ed)?|denied|violation|refused|forbidden|error|fail(?:ed)?)\b"
        + @"|\b(?:block(?:ed)?|denied|violation|refused|forbidden)\b.*\bsandbox\b"
        + @"|\bonly available in manifest\.lua\b"
        + @"|\b(?:not available|disabled) in sandbox\b"
        + @"|attempt to (?:index|call) (?:a )?nil value\b.*\b(?:os|io|package|debug|require|load|loadstring|dofile|loadfile|http_get|http_post|fetch_manifest_code(?:_ex)?|_G|_ENV|getfenv|setfenv)\b"
        + @"|attempt to (?:index|call) (?:global|field|upvalue|local) '(?:os|io|package|debug|require|load|loadstring|dofile|loadfile|popen|execute|http_get|http_post|fetch_manifest_code(?:_ex)?|_G|_ENV|getfenv|setfenv)'\s*\(a nil value\)"
        + @"|\b(?:os\.(?:execute|exit|remove|rename)|io\.(?:open|popen)|debug\.\w+|package\.\w+|loadstring|dofile|loadfile|http_get|http_post|fetch_manifest_code(?:_ex)?)\b.*\b(?:not available|disabled|blocked|denied|forbidden)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex SandboxBlockRegex();

    [GeneratedRegex(
        @"(?:failed to|cannot|could not|unable to)\s+(?:install|create|attach|enable|resolve|find|load|migrate|patch|hook)\b.*\b(?:hook|pattern|signature|steamclient|steamui)\b"
        + @"|(?:failed to|cannot|could not|unable to)\s+(?:hook|patch)\s+[A-Za-z0-9_.:]+"
        + @"|\bPatternLoader\b.*\b(?:failed to|cannot|could not|unable to)\s+(?:resolve|find|load|migrate)\b"
        + @"|\b(?:MH_CreateHook|MinHook)\b.*\b(?:failed|error)\b"
        + @"|(?<![/\\])\b(?:hook|pattern|signature)\b(?![/\\]).*\b(?:not found|missing|failed|mismatch|unresolved|broken|aborted|disabled)\b"
        + @"|\bauto-?migrat(?:ion|e)\s+failed\b"
        + @"|\bsteamclient(?:64)?(?:\.dll)?\b.*\b(?:failed to load|missing|not found|incompatible|mismatch)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex CriticalFailureRegex();

    public static IReadOnlyList<string> ExtractLatestSessionLines(
        IReadOnlyList<string> lines,
        DateTime? sessionCutoff = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        for (int i = lines.Count - 1; i >= 0; i--)
        {
            string line = lines[i];
            if (line.Contains("Log::Init()", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Log initialised at", StringComparison.OrdinalIgnoreCase)
                || line.Contains("AmethystTool init thread started", StringComparison.OrdinalIgnoreCase))
            {
                return [.. lines.Skip(i)];
            }
        }

        IReadOnlyList<string> sliced = lines.Count <= FallbackTailLineCount
            ? lines
            : [.. lines.Skip(lines.Count - FallbackTailLineCount)];

        if (sessionCutoff is not { } cutoff)
            return sliced;

        bool sawAnyTimestamp = false;
        bool inWindow = false;
        DateTime threshold = cutoff.AddSeconds(-2);
        var filtered = new List<string>();

        foreach (string line in sliced)
        {
            if (TryParseLineTimestamp(line, out DateTime ts))
            {
                sawAnyTimestamp = true;
                inWindow = ts >= threshold;
            }

            if (inWindow)
                filtered.Add(line);
        }

        return sawAnyTimestamp ? filtered : sliced;
    }

    public static DateTime? TryGetSessionStartTimestamp(IEnumerable<string> sessionLines)
    {
        ArgumentNullException.ThrowIfNull(sessionLines);

        foreach (string line in sessionLines)
        {
            if (TryParseLineTimestamp(line, out DateTime ts))
                return ts;
        }
        return null;
    }

    public static HealthLogAnalysis AnalyzeSessionLines(IEnumerable<string> lines, int filesScanned = 1)
    {
        ArgumentNullException.ThrowIfNull(lines);

        int critical = 0;
        int sandbox = 0;
        string? firstExcerpt = null;

        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;

            string? headerLevel = TryReadSpdlogHeaderLevel(line);
            if (headerLevel is "info" or "debug" or "trace")
                continue;

            bool isExplicitError = headerLevel is "error" or "err" or "critical" or "fatal"
                || SafeIsMatch(LeadingPlainErrorRegex(), line);

            // Exclude known benign warning lines before running heuristic regexes so mirror
            // retries (which sometimes contain words like "error:" or "failed") never false-positive.
            if (!isExplicitError && IsBenignWarning(line))
                continue;

            if (SafeIsMatch(SandboxBlockRegex(), line))
            {
                sandbox++;
                firstExcerpt ??= FormatExcerpt(line);
                continue;
            }

            if (isExplicitError)
            {
                critical++;
                firstExcerpt ??= FormatExcerpt(line);
                continue;
            }

            if (SafeIsMatch(CriticalFailureRegex(), line))
            {
                critical++;
                firstExcerpt ??= FormatExcerpt(line);
            }
        }

        return new HealthLogAnalysis(filesScanned, critical, sandbox, firstExcerpt);
    }

    private static bool IsBenignWarning(string line) =>
        line.Contains("RemoteToml(", StringComparison.OrdinalIgnoreCase)
        || line.Contains("[Http.cpp:", StringComparison.OrdinalIgnoreCase)
        || line.Contains("[Handler Disabled]", StringComparison.OrdinalIgnoreCase)
        || line.Contains("optional pattern cache", StringComparison.OrdinalIgnoreCase);

    private static string? TryReadSpdlogHeaderLevel(string line)
    {
        try
        {
            Match m = SpdlogHeaderLevelRegex().Match(line);
            return m.Success ? m.Groups["lvl"].Value.ToLowerInvariant() : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static bool TryParseLineTimestamp(string line, out DateTime timestamp)
    {
        timestamp = default;
        try
        {
            Match m = LineTimestampRegex().Match(line);
            if (!m.Success) return false;
            string raw = m.Groups["ts"].Value;
            return DateTime.TryParseExact(
                raw,
                ["yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss.ff", "yyyy-MM-dd HH:mm:ss.f", "yyyy-MM-dd HH:mm:ss"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out timestamp);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool SafeIsMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static string FormatExcerpt(string line)
    {
        string sanitized = LogSanitizer.SanitizePath(line);
        return sanitized.Length <= MaxExcerptLength
            ? sanitized
            : sanitized[..MaxExcerptLength] + "…";
    }
}

/// <summary>
/// 100% offline local health scanner for Steam binaries, AmethystTool v1.8.1 files/tools, and recent
/// engine logs. Never performs network requests and never writes inside the Steam folder.
/// </summary>
public class AmethystHealthScanService
{
    private const int LogTailMaxBytes = 64 * 1024;
    private const int LockedRetryDelayMs = 20;
    private const string BaselineFileName = "health-baseline.json";

    private static readonly Version MinToolsCliVersion = new(1, 5, 1);
    private static readonly JsonSerializerOptions ReadJsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteJsonOpts = new() { WriteIndented = true };

    private enum FileProbeStatus
    {
        Ok,
        Missing,
        Locked,
        Corrupt,
    }

    private readonly SteamService _steam;
    private readonly AmethystToolService _amethyst;
    private readonly InstallManifestService _manifests;
    private readonly string? _stateDirectoryOverride;
    private readonly string? _toolsDirectoryOverride;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Lock _gate = new();

    public AmethystHealthScanService(
        SteamService steam,
        AmethystToolService amethyst,
        InstallManifestService manifests)
        : this(steam, amethyst, manifests, stateDirectoryOverride: null, toolsDirectoryOverride: null, clock: null)
    {
    }

    internal AmethystHealthScanService(
        SteamService steam,
        AmethystToolService amethyst,
        InstallManifestService manifests,
        string? stateDirectoryOverride,
        string? toolsDirectoryOverride = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(steam);
        ArgumentNullException.ThrowIfNull(amethyst);
        ArgumentNullException.ThrowIfNull(manifests);

        _steam = steam;
        _amethyst = amethyst;
        _manifests = manifests;
        _stateDirectoryOverride = stateDirectoryOverride;
        _toolsDirectoryOverride = toolsDirectoryOverride;
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    internal string EffectiveStateDir => _stateDirectoryOverride ?? AppDataMigrator.CurrentDirectory;
    internal string BaselineFilePath => Path.Combine(EffectiveStateDir, BaselineFileName);

    public virtual Task<AmethystHealthReport> ScanAsync(CancellationToken ct = default) =>
        Task.Run(() => Scan(ct), ct);

    public AmethystHealthReport Scan(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (Environment.TickCount64 - _acceptedAtTick > AcceptReuseWindowMs) _justAccepted = [];
            DateTimeOffset now = _clock();
            string? steamDir = _steam.EffectivePath;
            HealthBaseline? existingBaseline = ReadBaseline();

            var (steamCheck, currentExe, currentClient, steamUpdated, prevVersion, currVersion, hasSavedBaseline) =
                InspectSteam(steamDir, existingBaseline, ct);

            ct.ThrowIfCancellationRequested();
            var (engineCheck, engineCorruptOrMissing, isEngineActive) = InspectEngine(steamDir, ct);

            ct.ThrowIfCancellationRequested();
            var (logsCheck, logsHaveFailures) = InspectLogs(steamDir, isEngineActive);

            HealthOverallStatus overall = ComputeOverallStatus(
                steamCheck.State, engineCheck.State, logsCheck.State, steamUpdated);

            bool isFirstBaseline = false;
            if (overall == HealthOverallStatus.Healthy && !hasSavedBaseline && steamDir is not null)
            {
                var baseline = new HealthBaseline(
                    HealthBaseline.CurrentSchemaVersion,
                    now.ToUniversalTime(),
                    AmethystHealthBaselineComparison.NormalizePath(steamDir),
                    currentExe,
                    currentClient,
                    _amethyst.InstalledTag);

                if (WriteBaseline(baseline))
                {
                    isFirstBaseline = true;
                    steamCheck = steamCheck with
                    {
                        Summary = string.Format(Resources.Strings.Health_Check_Steam_FirstBaseline, currVersion),
                    };
                }
            }

            bool canReinstall = engineCorruptOrMissing || logsHaveFailures;
            bool canAcceptBaseline = overall == HealthOverallStatus.SteamUpdated;

            AppLog.Log($"health-scan: status={overall} steamUpdated={steamUpdated} firstBaseline={isFirstBaseline} " +
                       $"steam={steamCheck.State} engine={engineCheck.State} logs={logsCheck.State}");

            return new AmethystHealthReport(
                overall,
                now,
                isFirstBaseline,
                steamUpdated,
                prevVersion,
                currVersion,
                steamCheck,
                engineCheck,
                logsCheck,
                canReinstall,
                canAcceptBaseline);
        }
    }

    /// <summary>Fingerprints from the last accepted baseline, consumed by the scan that follows it (guarded by
    /// <c>_gate</c>) so the two binaries are not hashed twice in a row.</summary>
    private (string Path, SteamBinaryFingerprint Fingerprint)[] _justAccepted = [];
    private long _acceptedAtTick;
    private const long AcceptReuseWindowMs = 5_000;

    private (FileProbeStatus Status, SteamBinaryFingerprint? Fingerprint) ProbeOrReuse(
        string path, string fileName, CancellationToken ct)
    {
        for (int i = 0; i < _justAccepted.Length; i++)
        {
            var (acceptedPath, fingerprint) = _justAccepted[i];
            if (!acceptedPath.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
            _justAccepted = [.. _justAccepted.Where((_, index) => index != i)]; // each entry serves once
            var info = new FileInfo(path);
            if (info.Exists && !IsReparsePoint(path) && info.Length == fingerprint.FileSizeBytes
                && fingerprint.LastWriteUtc == (DateTimeOffset)info.LastWriteTimeUtc)
                return (FileProbeStatus.Ok, fingerprint);
        }
        return ProbeBinaryFingerprint(path, fileName, ct);
    }

    public virtual Task<bool> AcceptCurrentSteamBaselineAsync(CancellationToken ct = default) =>
        Task.Run(() => AcceptCurrentSteamBaseline(ct), ct);

    public bool AcceptCurrentSteamBaseline(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            string? steamDir = _steam.EffectivePath;
            if (string.IsNullOrWhiteSpace(steamDir) || !Directory.Exists(steamDir))
                return false;

            string exePath = SteamService.SteamExePathFor(steamDir);
            string clientPath = Path.Combine(steamDir, "steamclient64.dll");
            var (exeStatus, exe) = ProbeBinaryFingerprint(exePath, "steam.exe", ct);
            var (clientStatus, client) = ProbeBinaryFingerprint(clientPath, "steamclient64.dll", ct);
            if (exeStatus != FileProbeStatus.Ok || exe is null
                || clientStatus != FileProbeStatus.Ok || client is null)
            {
                return false;
            }

            var baseline = new HealthBaseline(
                HealthBaseline.CurrentSchemaVersion,
                _clock().ToUniversalTime(),
                AmethystHealthBaselineComparison.NormalizePath(steamDir),
                exe,
                client,
                _amethyst.InstalledTag);
            bool saved = WriteBaseline(baseline);
            _justAccepted = saved ? [(exePath, exe), (clientPath, client)] : [];
            _acceptedAtTick = Environment.TickCount64;
            if (saved)
                AppLog.Log($"health-scan: accepted current Steam build {AmethystHealthBaselineComparison.FormatBuildLabel(client, exe)} as baseline");
            return saved;
        }
    }

    private static HealthOverallStatus ComputeOverallStatus(
        HealthCheckState steam, HealthCheckState engine, HealthCheckState logs, bool steamUpdated)
    {
        if (steam == HealthCheckState.Critical || engine == HealthCheckState.Critical || logs == HealthCheckState.Critical)
            return HealthOverallStatus.Critical;
        if (steamUpdated)
            return HealthOverallStatus.SteamUpdated;
        if (steam == HealthCheckState.Warning || engine == HealthCheckState.Warning || logs == HealthCheckState.Warning)
            return HealthOverallStatus.Attention;
        return HealthOverallStatus.Healthy;
    }

    private (HealthCheckItem Check, SteamBinaryFingerprint? Exe, SteamBinaryFingerprint? Client,
        bool SteamUpdated, string? PrevVersion, string? CurrVersion, bool HasSavedBaseline) InspectSteam(
        string? steamDir, HealthBaseline? baseline, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(steamDir) || !Directory.Exists(steamDir))
        {
            return (
                new HealthCheckItem(
                    "steam",
                    HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Steam_Title,
                    Resources.Strings.Health_Check_Steam_NoPath),
                null, null, false, null, null, false);
        }

        string exePath = SteamService.SteamExePathFor(steamDir);
        var (exeStatus, currentExe) = ProbeOrReuse(exePath, "steam.exe", ct);
        if (exeStatus != FileProbeStatus.Ok || currentExe is null)
        {
            bool locked = exeStatus == FileProbeStatus.Locked;
            return (
                new HealthCheckItem(
                    "steam",
                    locked ? HealthCheckState.Warning : HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Steam_Title,
                    string.Format(
                        locked ? Resources.Strings.Health_Check_Steam_Locked : Resources.Strings.Health_Check_Steam_Missing,
                        "steam.exe")),
                null, null, false, null, null, false);
        }

        string clientPath = Path.Combine(steamDir, "steamclient64.dll");
        var (clientStatus, currentClient) = ProbeOrReuse(clientPath, "steamclient64.dll", ct);
        if (clientStatus != FileProbeStatus.Ok || currentClient is null)
        {
            bool locked = clientStatus == FileProbeStatus.Locked;
            return (
                new HealthCheckItem(
                    "steam",
                    locked ? HealthCheckState.Warning : HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Steam_Title,
                    string.Format(
                        locked ? Resources.Strings.Health_Check_Steam_Locked : Resources.Strings.Health_Check_Steam_Missing,
                        "steamclient64.dll")),
                currentExe, null, false, null, null, false);
        }

        string currentLabel = AmethystHealthBaselineComparison.FormatBuildLabel(currentClient, currentExe);
        bool matchesBaselinePath = baseline is not null
            && AmethystHealthBaselineComparison.PathsMatch(baseline.SteamPath, steamDir)
            && baseline.SteamExe is not null
            && baseline.SteamClient64 is not null;

        if (!matchesBaselinePath)
        {
            return (
                new HealthCheckItem(
                    "steam",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Steam_Title,
                    string.Format(Resources.Strings.Health_Check_Steam_NoBaseline, currentLabel),
                    FormatBinaryDetail(currentExe, currentClient)),
                currentExe, currentClient, false, null, currentLabel, false);
        }

        bool exeChanged = AmethystHealthBaselineComparison.HasChanged(baseline!.SteamExe, currentExe);
        bool clientChanged = AmethystHealthBaselineComparison.HasChanged(baseline.SteamClient64, currentClient);
        if (exeChanged || clientChanged)
        {
            var (prevVer, currVer) = AmethystHealthBaselineComparison.FormatVersionTransition(
                baseline.SteamClient64, baseline.SteamExe, currentClient, currentExe);

            return (
                new HealthCheckItem(
                    "steam",
                    HealthCheckState.Warning,
                    Resources.Strings.Health_Check_Steam_Title,
                    string.Format(Resources.Strings.Health_Check_Steam_Updated, prevVer, currVer),
                    FormatBinaryDetail(currentExe, currentClient)),
                currentExe, currentClient, true, prevVer, currVer, true);
        }

        return (
            new HealthCheckItem(
                "steam",
                HealthCheckState.Healthy,
                Resources.Strings.Health_Check_Steam_Title,
                string.Format(Resources.Strings.Health_Check_Steam_Healthy, currentLabel),
                FormatBinaryDetail(currentExe, currentClient)),
            currentExe, currentClient, false, null, currentLabel, true);
    }

    private (HealthCheckItem Check, bool MissingOrCorrupt, bool IsEngineActive) InspectEngine(
        string? steamDir, CancellationToken ct)
    {
        ActiveBackend slotHolder = _amethyst.ActiveBackend;
        if (slotHolder is ActiveBackend.Mode or ActiveBackend.Custom)
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Engine_Title,
                    Resources.Strings.Health_Check_Engine_InactiveBackend,
                    slotHolder.ToString()),
                false, false);
        }

        if (string.IsNullOrWhiteSpace(steamDir) || !Directory.Exists(steamDir))
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Engine_Title,
                    Resources.Strings.Health_Check_Engine_NoSteam),
                true, false);
        }

        InstalledPlugin? record = _manifests.Load().Get(PluginIds.AmethystTool);
        string? installedTag = _amethyst.InstalledTag;
        bool anyExclusivePresent = AmethystToolPlan.ExclusiveFiles
            .Any(name => File.Exists(Path.Combine(steamDir, name)));

        // Fresh install, uninstalled cleanly, or no AmethystTool state in Steam or AppData: not an error.
        if (slotHolder == ActiveBackend.None
            && !anyExclusivePresent
            && record is null
            && string.IsNullOrWhiteSpace(installedTag))
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Engine_Title,
                    Resources.Strings.Health_Check_Engine_NotInstalled),
                false, false);
        }

        var criticalIssues = new List<string>();
        var lockedIssues = new List<string>();

        foreach (string fileName in AmethystToolPlan.PayloadFiles)
        {
            string fullPath = Path.Combine(steamDir, fileName);
            bool isToml = fileName.Equals(AmethystToolConfig.FileName, StringComparison.OrdinalIgnoreCase);
            string? expected = record?.Files.FirstOrDefault(f => f.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase))?.Sha256;
            bool compare = !isToml && !string.IsNullOrWhiteSpace(expected); // nothing to compare, nothing to hash
            FileProbeStatus status = ProbeEngineFile(fullPath, out string? actualSha, computeHash: compare, validateUtf8: isToml, ct);

            if (status == FileProbeStatus.Locked)
            {
                lockedIssues.Add(fileName);
                continue;
            }

            if (status != FileProbeStatus.Ok)
            {
                criticalIssues.Add(fileName);
                continue;
            }

            if (actualSha is not null && !actualSha.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                criticalIssues.Add(fileName);
            }
        }

        string toolsDir = ResolveToolsDirectory(steamDir);
        bool preToolsTag = _toolsDirectoryOverride is null
            && !Directory.Exists(toolsDir)
            && IsPreToolsEngineTag(installedTag);

        var missingToolsWarning = new List<string>();
        foreach (string toolName in AmethystToolPlan.ToolFiles)
        {
            string relName = $"{AmethystToolPlan.ToolsDirectory}/{toolName}";
            if (preToolsTag)
            {
                missingToolsWarning.Add(relName);
                continue;
            }

            string fullPath = Path.Combine(toolsDir, toolName);
            string? expectedToolSha = record?.Files.FirstOrDefault(f =>
                f.Name.Equals(toolName, StringComparison.OrdinalIgnoreCase)
                || f.Name.Equals(relName, StringComparison.OrdinalIgnoreCase))?.Sha256;
            FileProbeStatus toolStatus = ProbeEngineFile(fullPath, out string? toolSha,
                computeHash: !string.IsNullOrWhiteSpace(expectedToolSha), validateUtf8: false, ct);
            if (toolStatus == FileProbeStatus.Locked)
            {
                lockedIssues.Add(relName);
                continue;
            }

            if (toolStatus != FileProbeStatus.Ok)
            {
                criticalIssues.Add(relName);
                continue;
            }

            if (toolSha is not null && !toolSha.Equals(expectedToolSha, StringComparison.OrdinalIgnoreCase))
            {
                criticalIssues.Add(relName);
            }
        }

        if (criticalIssues.Count > 0)
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Engine_Title,
                    string.Format(Resources.Strings.Health_Check_Engine_MissingOrCorrupt, string.Join(", ", criticalIssues)),
                    LogSanitizer.SanitizePath(toolsDir)),
                true, true);
        }

        if (lockedIssues.Count > 0)
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Warning,
                    Resources.Strings.Health_Check_Engine_Title,
                    string.Format(Resources.Strings.Health_Check_Engine_Locked, string.Join(", ", lockedIssues)),
                    LogSanitizer.SanitizePath(toolsDir)),
                false, true);
        }

        if (missingToolsWarning.Count > 0)
        {
            return (
                new HealthCheckItem(
                    "engine",
                    HealthCheckState.Warning,
                    Resources.Strings.Health_Check_Engine_Title,
                    string.Format(Resources.Strings.Health_Check_Engine_ToolsMissingWarning, string.Join(", ", missingToolsWarning)),
                    LogSanitizer.SanitizePath(toolsDir)),
                false, true);
        }

        return (
            new HealthCheckItem(
                "engine",
                HealthCheckState.Healthy,
                Resources.Strings.Health_Check_Engine_Title,
                string.Format(Resources.Strings.Health_Check_Engine_Healthy, string.Join(", ", AmethystToolPlan.ToolFiles)),
                LogSanitizer.SanitizePath(toolsDir)),
            false, true);
    }

    private (HealthCheckItem Check, bool HasFailures) InspectLogs(string? steamDir, bool isEngineActive)
    {
        if (!isEngineActive)
        {
            return (
                new HealthCheckItem(
                    "logs",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Logs_Title,
                    Resources.Strings.Health_Check_Logs_None),
                false);
        }

        var logFiles = CollectLogFiles(steamDir);
        if (logFiles.Count == 0)
        {
            return (
                new HealthCheckItem(
                    "logs",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Logs_Title,
                    Resources.Strings.Health_Check_Logs_None),
                false);
        }

        // Inspect main.log first so its latest Log::Init() timestamp scopes ancillary logs
        // (platform.log, misc.log, ipc.log) that never write session start markers.
        logFiles.Sort(static (a, b) =>
        {
            bool aMain = Path.GetFileName(a).Equals("main.log", StringComparison.OrdinalIgnoreCase);
            bool bMain = Path.GetFileName(b).Equals("main.log", StringComparison.OrdinalIgnoreCase);
            return bMain.CompareTo(aMain);
        });

        int scanned = 0;
        int critical = 0;
        int sandbox = 0;
        string? firstExcerpt = null;
        DateTime? mainSessionCutoff = null;

        foreach (string logPath in logFiles)
        {
            IReadOnlyList<string> tail = ReadTailLines(logPath);
            if (tail.Count == 0) continue;

            bool isMain = Path.GetFileName(logPath).Equals("main.log", StringComparison.OrdinalIgnoreCase);
            var sessionLines = AmethystHealthLogAnalyzer.ExtractLatestSessionLines(tail, isMain ? null : mainSessionCutoff);
            if (isMain && mainSessionCutoff is null)
                mainSessionCutoff = AmethystHealthLogAnalyzer.TryGetSessionStartTimestamp(sessionLines);

            if (sessionLines.Count == 0)
                continue;

            scanned++;
            var result = AmethystHealthLogAnalyzer.AnalyzeSessionLines(sessionLines, filesScanned: 1);
            critical += result.CriticalCount;
            sandbox += result.SandboxBlockCount;
            firstExcerpt ??= result.FirstExcerpt;
        }

        if (scanned == 0)
        {
            return (
                new HealthCheckItem(
                    "logs",
                    HealthCheckState.Healthy,
                    Resources.Strings.Health_Check_Logs_Title,
                    Resources.Strings.Health_Check_Logs_None),
                false);
        }

        if (critical > 0 || sandbox > 0)
        {
            string summary = (critical, sandbox) switch
            {
                ( > 0, > 0) => string.Format(Resources.Strings.Health_Check_Logs_ErrorsAndSandbox, critical, sandbox, scanned),
                ( > 0, _) => string.Format(Resources.Strings.Health_Check_Logs_Errors, critical, scanned),
                _ => string.Format(Resources.Strings.Health_Check_Logs_Sandbox, sandbox, scanned),
            };

            return (
                new HealthCheckItem(
                    "logs",
                    HealthCheckState.Critical,
                    Resources.Strings.Health_Check_Logs_Title,
                    summary,
                    firstExcerpt),
                true);
        }

        return (
            new HealthCheckItem(
                "logs",
                HealthCheckState.Healthy,
                Resources.Strings.Health_Check_Logs_Title,
                string.Format(Resources.Strings.Health_Check_Logs_Clean, scanned)),
            false);
    }

    private string ResolveToolsDirectory(string steamDir)
    {
        if (!string.IsNullOrWhiteSpace(_toolsDirectoryOverride))
            return _toolsDirectoryOverride;

        string[] candidates =
        [
            _amethyst.EffectiveToolsDir,
            Path.Combine(steamDir, AmethystToolPlan.ToolsDirectory),
            Path.Combine(steamDir, "amethysttool", AmethystToolPlan.ToolsDirectory),
        ];

        foreach (string dir in candidates)
        {
            if (Directory.Exists(dir)
                && !IsReparsePoint(dir)
                && AmethystToolPlan.ToolFiles.Any(t => File.Exists(Path.Combine(dir, t)) && !IsReparsePoint(Path.Combine(dir, t))))
                return dir;
        }

        foreach (string dir in candidates)
        {
            if (Directory.Exists(dir) && !IsReparsePoint(dir))
                return dir;
        }

        return _amethyst.EffectiveToolsDir;
    }

    private List<string> CollectLogFiles(string? steamDir)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddFromDir(string? dir, string pattern)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || IsReparsePoint(dir))
                return;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                {
                    if (!IsReparsePoint(file) && seen.Add(file))
                        found.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
        }

        if (!string.IsNullOrWhiteSpace(steamDir) && Directory.Exists(steamDir))
        {
            AddFromDir(Path.Combine(steamDir, "amethysttool"), "*.log");
            AddFromDir(Path.Combine(steamDir, AmethystToolPlan.ToolsDirectory), "*.log");
            AddFromDir(steamDir, "amethysttool*.log");
        }

        AddFromDir(_toolsDirectoryOverride ?? _amethyst.EffectiveToolsDir, "*.log");
        return found;
    }

    private static (FileProbeStatus Status, SteamBinaryFingerprint? Fingerprint) ProbeBinaryFingerprint(
        string path, string fileName, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return (FileProbeStatus.Missing, null);
                if (IsReparsePoint(path)) return (FileProbeStatus.Corrupt, null);

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long size = stream.Length;
                if (size <= 0) return (FileProbeStatus.Corrupt, null);

                string sha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                string? version = ReadBinaryVersion(path);
                DateTimeOffset mtime = File.GetLastWriteTimeUtc(path);
                return (FileProbeStatus.Ok, new SteamBinaryFingerprint(fileName, version, sha, size, mtime));
            }
            catch (FileNotFoundException)
            {
                return (FileProbeStatus.Missing, null);
            }
            catch (UnauthorizedAccessException)
            {
                return (File.Exists(path) ? FileProbeStatus.Locked : FileProbeStatus.Missing, null);
            }
            catch (IOException)
            {
                if (!File.Exists(path)) return (FileProbeStatus.Missing, null);
                if (attempt == 0 && !ct.WaitHandle.WaitOne(LockedRetryDelayMs))
                    continue;
                ct.ThrowIfCancellationRequested();
                return (FileProbeStatus.Locked, null);
            }
        }

        return (File.Exists(path) ? FileProbeStatus.Locked : FileProbeStatus.Missing, null);
    }

    private static FileProbeStatus ProbeEngineFile(
        string path, out string? sha256, bool computeHash, bool validateUtf8, CancellationToken ct)
    {
        sha256 = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return FileProbeStatus.Missing;
                if (IsReparsePoint(path)) return FileProbeStatus.Corrupt;

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length <= 0) return FileProbeStatus.Corrupt;

                if (validateUtf8)
                {
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    byte[] bytes = ms.ToArray();
                    ReadOnlySpan<byte> body = bytes.AsSpan();
                    if (body.Length >= 3 && body[0] == 0xEF && body[1] == 0xBB && body[2] == 0xBF)
                        body = body[3..];
                    if (body.Length == 0 || body.IndexOf((byte)0) >= 0)
                        return FileProbeStatus.Corrupt;
                    _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(body);
                }

                if (computeHash)
                {
                    stream.Position = 0;
                    sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                }

                return FileProbeStatus.Ok;
            }
            catch (FileNotFoundException)
            {
                return FileProbeStatus.Missing;
            }
            catch (DecoderFallbackException)
            {
                return FileProbeStatus.Corrupt;
            }
            catch (UnauthorizedAccessException)
            {
                return File.Exists(path) ? FileProbeStatus.Locked : FileProbeStatus.Missing;
            }
            catch (IOException)
            {
                if (!File.Exists(path)) return FileProbeStatus.Missing;
                if (attempt == 0 && !ct.WaitHandle.WaitOne(LockedRetryDelayMs))
                    continue;
                ct.ThrowIfCancellationRequested();
                return FileProbeStatus.Locked;
            }
        }

        return File.Exists(path) ? FileProbeStatus.Locked : FileProbeStatus.Missing;
    }

    private static string? ReadBinaryVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileVersion)) return info.FileVersion.Trim();
            if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion.Trim();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FormatBinaryDetail(SteamBinaryFingerprint exe, SteamBinaryFingerprint client)
    {
        string exeHash = exe.Sha256 is { Length: >= 8 } ? exe.Sha256[..8] : "?";
        string clientHash = client.Sha256 is { Length: >= 8 } ? client.Sha256[..8] : "?";
        string exeVer = string.IsNullOrWhiteSpace(exe.FileVersion) ? exeHash : $"{exe.FileVersion} ({exeHash})";
        string clientVer = string.IsNullOrWhiteSpace(client.FileVersion) ? clientHash : $"{client.FileVersion} ({clientHash})";
        return $"steam.exe: {exeVer} · steamclient64.dll: {clientVer}";
    }

    private static bool IsPreToolsEngineTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string trimmed = tag.Trim().TrimStart('v', 'V');
        int dash = trimmed.IndexOf('-');
        if (dash >= 0) trimmed = trimmed[..dash];
        return Version.TryParse(trimmed, out Version? v) && v < MinToolsCliVersion;
    }

    private static IReadOnlyList<string> ReadTailLines(string path)
    {
        try
        {
            if (!File.Exists(path) || IsReparsePoint(path)) return [];

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0) return [];

            bool truncated = stream.Length > LogTailMaxBytes;
            if (!truncated)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var lines = new List<string>();
                while (reader.ReadLine() is { } line)
                    lines.Add(line);
                return lines;
            }

            stream.Seek(-LogTailMaxBytes, SeekOrigin.End);
            byte[] tailBytes = new byte[LogTailMaxBytes];
            int totalRead = 0;
            while (totalRead < tailBytes.Length)
            {
                int n = stream.Read(tailBytes, totalRead, tailBytes.Length - totalRead);
                if (n == 0) break;
                totalRead += n;
            }

            if (totalRead == 0) return [];
            // Skip the partial first line without copying the buffer.
            int firstNewline = Array.IndexOf(tailBytes, (byte)'\n', 0, totalRead);
            int start = firstNewline >= 0 && firstNewline < totalRead - 1 ? firstNewline + 1 : 0;

            using var ms = new MemoryStream(tailBytes, start, totalRead - start, writable: false);
            using var tailReader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            var tailLines = new List<string>();
            while (tailReader.ReadLine() is { } line)
                tailLines.Add(line);
            return tailLines;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private HealthBaseline? ReadBaseline()
    {
        try
        {
            if (!File.Exists(BaselineFilePath)) return null;
            var baseline = JsonSerializer.Deserialize<HealthBaseline>(File.ReadAllText(BaselineFilePath), ReadJsonOpts);
            if (baseline is null || baseline.SchemaVersion != HealthBaseline.CurrentSchemaVersion)
                return null;
            return baseline;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private bool WriteBaseline(HealthBaseline baseline)
    {
        try
        {
            Directory.CreateDirectory(EffectiveStateDir);
            AtomicFile.WriteAllText(
                BaselineFilePath,
                JsonSerializer.Serialize(baseline, WriteJsonOpts),
                inPlaceFallback: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Log($"health-scan: could not save baseline: {ex.Message}");
            return false;
        }
    }
}
