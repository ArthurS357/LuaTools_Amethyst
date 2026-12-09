using System.Globalization;
using System.IO;

namespace LuaToolsGui.Services.Backups;

/// <summary>
/// The optional safety net before a change to a game (1.11.0, off by default): a save backup through
/// <see cref="SaveBackupService"/> and a copy of the live lua in the <see cref="LuaVault"/> (as a labelled preset, so it
/// shows up in Depots and can be applied back). It never blocks the change: a failed snapshot is logged and reported
/// to the caller, which warns the user and carries on, leaving the game exactly as it was.
/// </summary>
public sealed class ChangeSnapshot(SaveBackupService saves, LuaVault vault, SettingsService settings)
{
    public bool Enabled => settings.SnapshotBeforeChanges;

    /// <summary>True when the setting is off, or both halves of the snapshot landed (or had nothing to copy).</summary>
    public async Task<bool> TakeAsync(long appId, string gameName, string reason, CancellationToken ct = default)
    {
        if (!Enabled || appId <= 0) return true;

        string saveOutcome;
        bool saveOk;
        try
        {
            var result = await saves.BackupSavesAsync(appId, gameName, ct);
            saveOutcome = result.Outcome.ToString();
            saveOk = result.Outcome is SaveBackupOutcome.Ok or SaveBackupOutcome.NoSaves or SaveBackupOutcome.SteamNotFound;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            saveOutcome = ex.GetType().Name;
            saveOk = false;
        }

        var (luaOk, luaOutcome) = await Task.Run(() => SnapshotLua(appId), ct);
        AppLog.Log($"snapshot before {reason} for {appId}: saves {saveOutcome}, lua {luaOutcome}");
        return saveOk && luaOk;
    }

    /// <summary>
    /// Capture the live lua. <see cref="LuaVault.Capture"/> is content-addressed: identical bytes return the variant
    /// already stored and nothing is renamed; only a variant this call created gets the "Snapshot" label.
    /// </summary>
    internal (bool Ok, string Outcome) SnapshotLua(long appId)
    {
        // Never blocks the change: a locked index.json or a full disk is reported, not thrown.
        try { return SnapshotLuaCore(appId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, ex.GetType().Name);
        }
    }

    private (bool Ok, string Outcome) SnapshotLuaCore(long appId)
    {
        if (vault.LivePath(appId) is not { } live || !File.Exists(live)) return (true, "none installed");
        var before = vault.GetVariants(appId).Select(static v => v.Hash).ToHashSet(StringComparer.Ordinal);
        var variant = vault.Capture(appId, live, LuaVariantKind.Preset);
        if (variant is null) return (false, "capture failed");
        if (before.Contains(variant.Hash)) return (true, "already in the vault");

        string label = string.Format(CultureInfo.CurrentCulture, Resources.Strings.Snapshot_Label,
            DateTime.Now.ToString("g", CultureInfo.CurrentCulture));
        vault.Rename(appId, variant.Hash, label);
        return (true, "captured");
    }
}
