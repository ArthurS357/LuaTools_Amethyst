using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public sealed record SandboxScanItem(long AppId, bool Ok, string? Reason)
{
    public string AppIdText => AppId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Offline, read-only: every installed <c>&lt;appid&gt;.lua</c> through the same screen the installer
/// and the engine sandbox rules use (<see cref="LuaManifestValidator"/>).</summary>
public static class SandboxCompatScan
{
    public static IReadOnlyList<SandboxScanItem> Scan(string? stPlugInDir)
    {
        if (stPlugInDir is null || !Directory.Exists(stPlugInDir)) return [];
        var items = new List<SandboxScanItem>();
        foreach (var (appId, path) in LuaInstaller.EnumerateInstalled(stPlugInDir).OrderBy(e => e.AppId))
        {
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                items.Add(new SandboxScanItem(appId, false, Strings.Engine_Scan_Unreadable));
                continue;
            }
            var screen = LuaManifestValidator.ScreenForEngine(text, path);
            items.Add(new SandboxScanItem(appId, !screen.Rejected, screen.Reason));
        }
        return items;
    }
}

/// <summary>Extensions > Motor diagnostics: the <c>[log] level</c> selector and the sandbox compatibility check.</summary>
public sealed partial class EngineToolsViewModel(AmethystToolService? engine = null, SteamService? steam = null) : ObservableObject
{
    private bool _loading;
    private int _writeVersion;
    private string? _appliedLogLevel;

    public IReadOnlyList<string> LogLevels => AmethystToolConfig.LogLevels;

    [ObservableProperty] private string? _selectedLogLevel;
    [ObservableProperty] private bool _canEditLogLevel;
    [ObservableProperty] private string? _logLevelStatus;
    [ObservableProperty] private bool _logLevelFailed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    private bool _isScanning;
    [ObservableProperty] private string? _scanSummary;

    /// <summary>Only the flagged files; the OK ones are counted in <see cref="ScanSummary"/>.</summary>
    public ObservableCollection<SandboxScanItem> Flagged { get; } = [];

    public void Load()
    {
        _loading = true;
        try
        {
            bool hasConfig = engine?.ReadShadowSettings() is not null;
            CanEditLogLevel = hasConfig;
            string? level = hasConfig ? engine!.ReadLogLevel() : null;
            // A level the engine accepts but the selector does not offer (warn, error) is shown as the file has
            // it, with nothing selected: claiming "info" would misstate the file until the user picks a level.
            bool offered = level is null || LogLevels.Contains(level);
            SelectedLogLevel = level is not null && offered ? level : hasConfig && offered ? "info" : null;
            _appliedLogLevel = SelectedLogLevel;
            LogLevelStatus = !hasConfig ? Strings.Engine_LogLevel_NoConfig
                : offered ? null
                : $"[log] level = \"{level}\"";
            LogLevelFailed = false;
        }
        finally { _loading = false; }
    }

    partial void OnSelectedLogLevelChanged(string? value)
    {
        if (_loading || value is null || engine is null) return;
        _ = ApplyLogLevelAsync(value);
    }

    internal async Task ApplyLogLevelAsync(string level)
    {
        int version = ++_writeVersion;
        bool ok;
        string? error;
        try
        {
            (ok, error) = await engine!.SetLogLevelAsync(level);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ok = false;
            error = ex.Message;
        }

        if (version != _writeVersion) return;

        if (ok)
        {
            _appliedLogLevel = level;
            LogLevelFailed = false;
            LogLevelStatus = string.Format(Strings.Engine_LogLevel_Saved, level);
            return;
        }

        LogLevelFailed = true;
        LogLevelStatus = string.Format(Strings.Engine_LogLevel_Failed, LogSanitizer.SanitizePath(error ?? ""));
        _loading = true;
        try
        {
            SelectedLogLevel = _appliedLogLevel;
        }
        finally
        {
            _loading = false;
        }
    }

    private bool CanScan() => !IsScanning;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        IsScanning = true;
        try
        {
            var items = await Task.Run(() => SandboxCompatScan.Scan(steam?.StPlugInDir));
            Flagged.Clear();
            foreach (var item in items.Where(i => !i.Ok)) Flagged.Add(item);
            ScanSummary = items.Count == 0
                ? Strings.Engine_Scan_None
                : string.Format(Strings.Engine_Scan_Summary, items.Count - Flagged.Count, Flagged.Count);
            AppLog.Log($"sandbox check: {items.Count - Flagged.Count} ok, {Flagged.Count} flagged");
        }
        finally { IsScanning = false; }
    }
}
