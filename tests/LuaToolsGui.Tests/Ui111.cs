using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;

namespace LuaToolsGui.Tests;

/// <summary>Shared helpers for the 1.11.0 feature tests: offscreen windows, layout pumping, alpha blending
/// for contrast checks over tinted surfaces, and a sandboxed Steam + vault that never touches the real ones.</summary>
internal static class Ui111
{
    public static Window Offscreen(UIElement content, double width, double height) => new()
    {
        Width = width,
        Height = height,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
        Content = content,
    };

    public static void Pump(Window window)
    {
        for (int i = 0; i < 5; i++)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
        }
    }

    public static Color Brush(string key) =>
        ((SolidColorBrush)Application.Current.TryFindResource(key)).Color;

    /// <summary><paramref name="top"/> painted over <paramref name="bottom"/> (source-over, opaque result).</summary>
    public static Color Over(Color top, Color bottom)
    {
        double a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    /// <summary>Contrast of a text brush over a stack of (possibly translucent) surfaces, bottom first.</summary>
    public static double TextContrast(string text, params string[] surfacesBottomFirst)
    {
        Color bg = Brush(surfacesBottomFirst[0]);
        foreach (string s in surfacesBottomFirst.Skip(1)) bg = Over(Brush(s), bg);
        return Wcag.Contrast(Over(Brush(text), bg), bg);
    }

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }

    public sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>A Steam folder, a lua vault and a manifest backup vault under a temp root.</summary>
    public sealed class Sandbox : IDisposable
    {
        public string Root { get; }
        public string SteamRoot { get; }
        public string PlugDir { get; }
        public string DepotCache { get; }
        public string BackupDir { get; }
        public SettingsService Settings { get; }
        public SteamService Steam { get; }
        public CacheService Cache { get; }
        public LuaVault Vault { get; }
        public LuaInstaller Installer { get; }
        public SteamAppListCache AppList { get; }
        public ToastService Toast { get; } = new();
        public ManifestBackupService Backups { get; }

        public Sandbox(string root, bool vaultOn = true)
        {
            Root = root;
            SteamRoot = Path.Combine(root, "Steam");
            PlugDir = Path.Combine(SteamRoot, "config", "stplug-in");
            DepotCache = Path.Combine(SteamRoot, "depotcache");
            BackupDir = Path.Combine(root, "vault-backup");
            Directory.CreateDirectory(PlugDir);
            Directory.CreateDirectory(DepotCache);
            Directory.CreateDirectory(BackupDir);
            Settings = new SettingsService(Path.Combine(root, "settings")) { SteamPathOverride = SteamRoot };
            if (vaultOn)
            {
                Settings.ManifestBackupFolder = BackupDir;
                Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
            }
            Steam = new SteamService(Settings);
            Cache = new CacheService(Path.Combine(root, "cache"));
            Vault = new LuaVault(() => Steam.StPlugInDir, Path.Combine(root, "luavault"));
            Installer = new LuaInstaller(Steam, Settings, Cache, Vault);
            AppList = new SteamAppListCache(Path.Combine(root, "applist.json"), new NoNetwork());
            Backups = new ManifestBackupService(Settings, Steam, Installer, AppList, Toast);
        }

        /// <summary>Put a lua-only package for <paramref name="appId"/> into the backup vault.</summary>
        public void Vaulted(long appId, string name) =>
            ManifestBackupStore.BackupGenerated(appId, System.Text.Encoding.UTF8.GetBytes($"addappid({appId})\n"),
                new Dictionary<long, string>(), DepotCache, BackupDir, name).Failed.Should().BeFalse();

        public void Dispose() => Backups.Dispose();
    }
}
