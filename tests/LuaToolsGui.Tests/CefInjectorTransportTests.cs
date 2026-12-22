using System.IO;
using System.Net.WebSockets;
using System.Text;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// One CDP call over a stand-in socket: how the reply bytes are decoded, and that no step of it can hang the
/// injection loop. No Steam and no port: the real endpoint is pinned to 8080.
/// </summary>
public sealed class CefInjectorTransportTests : IDisposable
{
    private const string WsUrl = "ws://127.0.0.1:8080/devtools/page/1";

    /// <summary>How long a call may take before the test calls it hung. Well above the 200 ms budget.</summary>
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(5);

    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static Task Never(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);

    /// <summary>Sends through <paramref name="send"/>, then hands out <paramref name="frames"/> one per receive,
    /// the last one closing the message; with none left it stays silent.</summary>
    private sealed class FakeSocket(Func<CancellationToken, Task> send, params byte[][] frames) : WebSocket
    {
        private int _next;
        public bool Disposed { get; private set; }

        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() => Disposed = true;
        public override Task CloseAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct) => send(ct);

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            if (_next >= frames.Length) await Never(ct);
            byte[] frame = frames[_next++];
            frame.CopyTo(buffer.Array!, buffer.Offset);
            return new WebSocketReceiveResult(frame.Length, WebSocketMessageType.Text, _next == frames.Length);
        }
    }

    private CefInjectorService Service(Func<CancellationToken, Task<WebSocket>> open, TimeSpan? timeout = null) =>
        new(new SteamService(new SettingsService(_dir)), NullLogger<CefInjectorService>.Instance)
        {
            OpenSocket = (_, ct) => open(ct),
            CdpTimeout = timeout ?? TimeSpan.FromMilliseconds(200),
        };

    private static Task<string> Evaluate(CefInjectorService cdp, CancellationToken ct = default) =>
        cdp.EvaluateReturnAsync("tab", WsUrl, "1", ct).WaitAsync(Hung);

    [Fact]
    public async Task A_character_split_between_two_frames_arrives_whole()
    {
        const string text = "Ação concluída — 日本語 🎮";
        byte[] reply = Encoding.UTF8.GetBytes(
            """{"id":1,"result":{"result":{"type":"string","value":"TEXT"}}}""".Replace("TEXT", text));
        // One byte per frame: every multi-byte character is split.
        var socket = new FakeSocket(_ => Task.CompletedTask, reply.Select(b => new[] { b }).ToArray());

        (await Evaluate(Service(_ => Task.FromResult<WebSocket>(socket), Hung))).Should().Be(text);
    }

    [Fact]
    public async Task A_connect_that_never_answers_is_abandoned()
    {
        var cdp = Service(async ct => { await Never(ct); return null!; });

        (await Evaluate(cdp)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]  // the send never completes
    [InlineData(false)] // the page never replies
    public async Task A_stuck_socket_is_abandoned_and_dropped(bool stuckOnSend)
    {
        var socket = new FakeSocket(stuckOnSend ? Never : _ => Task.CompletedTask);

        (await Evaluate(Service(_ => Task.FromResult<WebSocket>(socket)))).Should().BeEmpty();
        socket.Disposed.Should().BeTrue();
    }

    [Fact]
    public async Task Stopping_the_app_cancels_a_call_without_waiting_for_the_timeout()
    {
        var socket = new FakeSocket(Never);
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var cdp = Service(_ => Task.FromResult<WebSocket>(socket), TimeSpan.FromMinutes(5));

        (await Evaluate(cdp, stopping.Token)).Should().BeEmpty();
    }
}
