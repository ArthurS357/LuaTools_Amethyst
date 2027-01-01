using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using LuaToolsGui.Services;

namespace LuaToolsGui.Tests;

/// <summary>
/// §5.1. Keeps the suite off the developer's machine state and off the network. A module initializer runs when
/// the test assembly loads, before any test or fixture can touch the app, and (1) moves the whole
/// <c>%AppData%\LuaToolsAmethyst</c> tree (log, settings, caches, vault...) to a per-run temp directory and
/// (2) sends every non-loopback HTTP request to a local sinkhole, so it fails as it would with no network.
/// </summary>
internal static class TestLogRedirect
{
    internal static readonly string Dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests-log", Guid.NewGuid().ToString("N"));

    /// <summary>Read the log while other tests may be appending to it (FileShare.ReadWrite, or the read races
    /// the writer into a sharing violation).</summary>
    internal static string ReadLog()
    {
        if (!File.Exists(AppLog.FilePath)) return string.Empty;   // nothing logged yet: the dir is created on first write
        using var fs = new FileStream(AppLog.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    internal static string[] ReadLogLines() =>
        ReadLog().Split("\r\n").SelectMany(s => s.Split('\n')).ToArray();

    [ModuleInitializer]
    internal static void Init()
    {
        // Before AppLog: static paths all over the app capture CurrentDirectory the first time they are read.
        AppDataMigrator.CurrentDirectory = Path.Combine(Dir, AppDataMigrator.CurrentFolderName);
        AppLog.FilePath = Path.Combine(Dir, "plugin-backend.log");
        // Every handler that keeps the default proxy settings dials this instead.
        HttpClient.DefaultProxy = new OfflineProxy(StartSinkhole());
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
        };
    }

    /// <summary>The loopback exception is explicit because <see cref="WebProxy"/> on .NET 10 does not make it,
    /// and the suite talks to its own local servers.</summary>
    private sealed class OfflineProxy(Uri sinkhole) : IWebProxy
    {
        public ICredentials? Credentials { get; set; }
        public bool IsBypassed(Uri host) => host.IsLoopback;
        public Uri GetProxy(Uri destination) => sinkhole;
    }

    /// <summary>A loopback listener that answers 502 to everything. It has to be a real one: .NET swallows an
    /// exception thrown by <see cref="IWebProxy.GetProxy"/> and connects directly.</summary>
    private static Uri StartSinkhole()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        new Thread(() =>
        {
            byte[] refusal = "HTTP/1.1 502 The test suite is offline\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
            var request = new byte[8192];
            while (true)
            {
                try
                {
                    using var client = listener.AcceptTcpClient();
                    client.ReceiveTimeout = 5000;
                    var stream = client.GetStream();
                    stream.ReadAtLeast(request, 1, throwOnEndOfStream: false);
                    stream.Write(refusal);
                }
                catch (Exception ex) when (ex is IOException or SocketException) { /* the client gave up */ }
            }
        })
        { IsBackground = true }.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
    }
}
