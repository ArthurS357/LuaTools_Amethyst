using System.Diagnostics;
using System.IO;

namespace LuaToolsGui.Services;

/// <summary>
/// Pure path validation and safe Explorer launch for Steam game installation folders.
/// Refuses anything outside <c>steamapps\common\&lt;InstallDir&gt;</c>, traversal, UNC/device paths,
/// URLs, or missing directories (so this can never be turned into a file/binary/URL launcher).
/// </summary>
public static class GameFolderPolicy
{
    private static readonly char[] PathSeparators = ['\\', '/'];

    // Wildcards, '<' '>' '|' ':' (alternate data streams) and control chars: .NET's GetInvalidPathChars
    // no longer lists '<' '>' '*' '?', so a segment is checked against the file-name set instead.
    private static readonly char[] InvalidSegmentChars = Path.GetInvalidFileNameChars();

    /// <summary>CON, PRN, AUX, NUL, COM1-9, LPT1-9 (also with an extension, e.g. "nul.txt"): Win32 maps
    /// these to devices, never to a folder.</summary>
    private static bool IsReservedDeviceName(string segment)
    {
        int dot = segment.IndexOf('.');
        string stem = (dot < 0 ? segment : segment[..dot]).TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (stem.Length == 4
                && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] is (>= '1' and <= '9') or '¹' or '²' or '³');
    }

    /// <summary>
    /// Validate that <paramref name="candidatePath"/> is a local, absolute directory strictly inside
    /// a <c>steamapps\common</c> folder and currently exists on disk.
    /// </summary>
    public static bool TryValidateGameFolder(
        string? candidatePath,
        out string canonicalPath,
        Func<string, bool>? directoryExists = null)
    {
        canonicalPath = string.Empty;
        if (string.IsNullOrWhiteSpace(candidatePath))
            return false;

        if (candidatePath.Contains('"', StringComparison.Ordinal)
            || candidatePath.Contains("://", StringComparison.Ordinal)
            || candidatePath.StartsWith(@"\\", StringComparison.Ordinal)
            || candidatePath.StartsWith("//", StringComparison.Ordinal)
            || candidatePath.StartsWith('\\')
            || candidatePath.StartsWith('/')
            || candidatePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        if (candidatePath.Length < 3
            || !char.IsAsciiLetter(candidatePath[0])
            || candidatePath[1] != ':'
            || (candidatePath[2] != '\\' && candidatePath[2] != '/')
            || candidatePath.IndexOf(':', 2) >= 0
            || !Path.IsPathFullyQualified(candidatePath))
        {
            return false;
        }

        string trimmed = candidatePath.TrimEnd(PathSeparators);
        if (trimmed.Length <= 2)
            return false;

        string[] rawSegments = trimmed.Split(PathSeparators, StringSplitOptions.None);
        if (rawSegments.Length < 4 || rawSegments[0].Length != 2)
            return false;

        for (int i = 1; i < rawSegments.Length; i++)
        {
            string seg = rawSegments[i];
            if (string.IsNullOrWhiteSpace(seg)
                || seg is "." or ".."
                || seg.EndsWith('.')
                || seg.EndsWith(' ')
                || seg.IndexOfAny(InvalidSegmentChars) >= 0
                || IsReservedDeviceName(seg))
            {
                return false;
            }
        }

        string full;
        try
        {
            full = Path.GetFullPath(trimmed).TrimEnd(PathSeparators);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        string[] parts = full.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries);
        int commonIdx = -1;
        for (int i = 1; i + 1 < parts.Length; i++)
        {
            if (string.Equals(parts[i], "steamapps", StringComparison.OrdinalIgnoreCase)
                && string.Equals(parts[i + 1], "common", StringComparison.OrdinalIgnoreCase))
            {
                commonIdx = i + 1;
                break;
            }
        }

        if (commonIdx < 0 || commonIdx + 1 >= parts.Length)
            return false;

        string commonRoot = string.Join(Path.DirectorySeparatorChar, parts[..(commonIdx + 1)]);
        string relativeChild = string.Join(Path.DirectorySeparatorChar, parts[(commonIdx + 1)..]);
        if (!FixAnalyzer.IsContained(commonRoot, relativeChild, out string contained))
            return false;

        string normalized = contained.TrimEnd(PathSeparators);
        if (string.Equals(normalized, commonRoot, StringComparison.OrdinalIgnoreCase))
            return false;

        Func<string, bool> exists = directoryExists ?? Directory.Exists;
        if (!exists(normalized))
            return false;

        canonicalPath = normalized;
        return true;
    }

    /// <summary>
    /// Open a validated game directory in Windows Explorer without shell execution or binary invocation.
    /// </summary>
    public static void OpenInExplorer(string? candidatePath)
    {
        if (!TryValidateGameFolder(candidatePath, out string canonical))
            throw new ArgumentException("Game install folder is missing or outside steamapps\\common.", nameof(candidatePath));

        Process.Start(ExplorerStartInfo(canonical))?.Dispose();
    }

    /// <summary>
    /// Always quoted, like <see cref="SteamService.OpenFolder"/>: Explorer splits an unquoted argument at a comma,
    /// and ArgumentList only quotes on whitespace. Safe because a validated path holds no '"' and no trailing '\'.
    /// Full path to the Windows Explorer: a bare name is searched in the app folder and working directory first.
    /// </summary>
    internal static ProcessStartInfo ExplorerStartInfo(string canonical) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{canonical}\"")
        {
            UseShellExecute = false,
        };
}
