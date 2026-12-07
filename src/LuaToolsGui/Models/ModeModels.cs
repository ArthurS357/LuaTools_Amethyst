using System.Text.Json.Serialization;

namespace LuaToolsGui.Models;

/// <summary>The Steam fixes. Mutually exclusive — only one is active at a time. Each fetches its
/// own files from its own release; switching overwrites as needed but doesn't delete old files.</summary>
/// <remarks>
/// <see cref="CloudRedirect"/> is a TOMBSTONE: the backend was removed (repository gone, outside this fork's
/// privacy policy) and nothing installs, detects or offers it. The member stays so a settings.json or install
/// record written by an older build still parses, and so the members after it keep their numeric values;
/// <c>ActiveBackendPolicy.ActiveMode</c> reads it as "no mode". Do not reuse or delete it.
/// </remarks>
public enum UnlockerMode { SteamTools, OpenSteamTools, CloudRedirect, OpenSteamToolsNightly }

/// <summary>How a mode's files are delivered/installed.</summary>
public enum ModeKind
{
    Loose,  // loose DLL assets copied into the Steam root (each verified by its own digest)
    Zip,    // a single release zip to download, verify, and extract
}

/// <summary>State of a mode's files vs. the latest GitHub release.</summary>
public enum ModeStatus
{
    Unknown,        // offline / GitHub unreachable / Steam not located
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    UserManaged,    // Custom mode: the user manages their own Steam DLLs; app only manages stplug-in/*.lua
}

/// <summary>
/// Static description of one unlocker backend: where its files come from and what to place/clean.
/// </summary>
public sealed record ModeDefinition(
    UnlockerMode Mode,
    string DisplayName,
    string Description,
    ModeKind Kind,
    string Owner,
    string Repo,
    string? FixedTag,        // e.g. "ST"; null → use the repo's latest release
    string[] PlaceFiles,     // files that end up in the Steam root (for status/verify)
    string? ZipAssetPattern, // e.g. "OpenSteamTool-{version}-Release.zip"; null unless Kind == Zip
    string? HiddenUnlessFile = null, // if set, the card is hidden unless this file exists in the Steam root (or the mode is active)

    /// <summary>
    /// No longer offered: the card is not shown and <c>UnlockerService.InstallAsync</c> refuses it.
    ///
    /// <para>
    /// The definition itself stays, and that is the point of a flag rather than a deletion. The enum member
    /// is a persisted key — it names the manifest record (<c>PluginIds.ForMode</c>) that says which files
    /// this mode put in the Steam root, and it is what <c>PluginRemovalService.ClaimedByOthers</c> consults
    /// so a still-installed mode's proxy DLLs are not deleted out from under it. Dropping it would strand
    /// both.
    /// </para>
    ///
    /// <para>
    /// A retired mode that is still the ACTIVE one keeps its card, because that card is the only way to
    /// uninstall what is already on disk. It can never be selected again.
    /// </para>
    /// </summary>
    bool Retired = false);

// ── GitHub release API DTOs ─────────────────────────────────────────
public sealed class GithubRelease
{
    [JsonPropertyName("tag_name")] public string TagName { get; init; } = "";
    // published_at is reliable for ordering; the /releases list array itself sorts by created_at
    // (which can be identical across tags created at once), so sort by this to find the latest.
    [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; init; }
    [JsonPropertyName("assets")] public List<GithubAsset> Assets { get; init; } = [];

    /// <summary>Set after parsing when an API mirror served this JSON (<see cref="Services.GithubProxy.CameFromMirror"/>):
    /// every digest in it is then the mirror's word, which must not vouch for a mirror's bytes too.</summary>
    [JsonIgnore] public bool ServedByMirror { get; init; }

    /// <summary>This release as received through <paramref name="servedByMirror"/> (a copy: the DTO stays a snapshot).</summary>
    public GithubRelease WithServedByMirror(bool servedByMirror) => servedByMirror == ServedByMirror
        ? this
        : new() { TagName = TagName, PublishedAt = PublishedAt, Assets = Assets, ServedByMirror = servedByMirror };
}

public sealed class GithubAsset
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("browser_download_url")] public string DownloadUrl { get; init; } = "";
    [JsonPropertyName("digest")] public string? Digest { get; init; } // "sha256:<hex>"
}

/// <summary>Queried state for one mode — what a Mode-page card binds to.</summary>
public sealed record ModeState(
    UnlockerMode Mode,
    ModeStatus Status,
    bool IsActive,           // is this the currently-selected (active) mode
    string? LatestVersion);  // resolved release tag (for display)

/// <summary>Outcome of installing/switching to a mode. Mirrors LuaInstaller.InstallResult.</summary>
public sealed record ModeInstallResult(bool Success, string? Error, IReadOnlyList<string> Failed)
{
    public static ModeInstallResult Ok() => new(true, null, []);
    public static ModeInstallResult Fail(string error) => new(false, error, []);
}
