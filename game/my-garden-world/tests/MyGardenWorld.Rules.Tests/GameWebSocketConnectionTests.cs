using System.IO.Pipelines;
using System.Net.WebSockets;
using System.Text;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameWebSocketConnectionTests
{
    private static CancellationTokenSource CreateTimeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(10));
        return source;
    }

    [Fact]
    public async Task ReceiveTextAsync_reassembles_fragmented_utf8_text_messages()
    {
        await using var pair = LoopbackPair.Create();
        using var timeout = CreateTimeout();
        var first = Encoding.UTF8.GetBytes("hello ");
        var second = Encoding.UTF8.GetBytes("世界😀");

        await pair.Server.SendAsync(first.AsMemory(), WebSocketMessageType.Text, endOfMessage: false, timeout.Token);
        await pair.Server.SendAsync(second.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, timeout.Token);

        Assert.Equal("hello 世界😀", await pair.Client.ReceiveTextAsync(timeout.Token));
    }

    [Fact]
    public async Task SendTextAsync_delivers_one_complete_text_message_and_serializes_concurrent_sends()
    {
        await using var pair = LoopbackPair.Create();
        using var timeout = CreateTimeout();

        await pair.Client.SendTextAsync("single", timeout.Token);
        var buffer = new byte[128];
        var single = await pair.Server.ReceiveAsync(buffer.AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Text, single.MessageType);
        Assert.True(single.EndOfMessage);
        Assert.Equal("single", Encoding.UTF8.GetString(buffer, 0, single.Count));

        var firstSend = pair.Client.SendTextAsync("first", timeout.Token).AsTask();
        var secondSend = pair.Client.SendTextAsync("second", timeout.Token).AsTask();
        await Task.WhenAll(firstSend, secondSend);

        var messages = new List<string>();
        for (var index = 0; index < 2; index++)
        {
            var result = await pair.Server.ReceiveAsync(buffer.AsMemory(), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            Assert.True(result.EndOfMessage);
            messages.Add(Encoding.UTF8.GetString(buffer, 0, result.Count));
        }

        Assert.Equal(["first", "second"], messages.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReceiveTextAsync_returns_null_when_peer_sends_close()
    {
        await using var pair = LoopbackPair.Create();
        using var timeout = CreateTimeout();

        await pair.Server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);

        Assert.Null(await pair.Client.ReceiveTextAsync(timeout.Token));
        Assert.Equal(WebSocketCloseStatus.NormalClosure, pair.Client.CloseStatus);
        await pair.Client.CloseAsync(timeout.Token);
    }

    [Fact]
    public async Task ReceiveTextAsync_rejects_oversized_binary_and_invalid_utf8_messages()
    {
        await using (var oversized = LoopbackPair.Create(maxMessageBytes: 4))
        {
            using var timeout = CreateTimeout();
            await oversized.Server.SendAsync(Encoding.UTF8.GetBytes("12345").AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await oversized.Client.ReceiveTextAsync(timeout.Token));
        }

        await using (var binary = LoopbackPair.Create())
        {
            using var timeout = CreateTimeout();
            await binary.Server.SendAsync(new byte[] { 1, 2, 3 }.AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await binary.Client.ReceiveTextAsync(timeout.Token));
        }

        await using (var invalidUtf8 = LoopbackPair.Create())
        {
            using var timeout = CreateTimeout();
            await invalidUtf8.Server.SendAsync(new byte[] { 0xFF }.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
            await Assert.ThrowsAsync<WebSocketException>(async () => await invalidUtf8.Client.ReceiveTextAsync(timeout.Token));
        }
    }

    private sealed class LoopbackPair : IAsyncDisposable
    {
        private readonly Pipe _clientToServer = new();
        private readonly Pipe _serverToClient = new();
        private readonly Stream _clientToServerReader;
        private readonly Stream _clientToServerWriter;
        private readonly Stream _serverToClientReader;
        private readonly Stream _serverToClientWriter;
        private readonly DuplexStream _clientStream;
        private readonly DuplexStream _serverStream;
        private readonly WebSocket _clientSocket;
        private readonly WebSocket _serverSocket;

        private LoopbackPair(int maxMessageBytes)
        {
            _clientToServerReader = _clientToServer.Reader.AsStream();
            _clientToServerWriter = _clientToServer.Writer.AsStream();
            _serverToClientReader = _serverToClient.Reader.AsStream();
            _serverToClientWriter = _serverToClient.Writer.AsStream();
            _clientStream = new DuplexStream(_serverToClientReader, _clientToServerWriter);
            _serverStream = new DuplexStream(_clientToServerReader, _serverToClientWriter);
            _clientSocket = WebSocket.CreateFromStream(_clientStream, new WebSocketCreationOptions { IsServer = false });
            _serverSocket = WebSocket.CreateFromStream(_serverStream, new WebSocketCreationOptions { IsServer = true });
            Client = new GameWebSocketConnection(_clientSocket, maxMessageBytes);
        }

        public GameWebSocketConnection Client { get; }

        public WebSocket Server => _serverSocket;

        public static LoopbackPair Create(int maxMessageBytes = GameWebSocketConnection.DefaultMaxMessageBytes) =>
            new(maxMessageBytes);

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            _serverSocket.Dispose();
            _clientStream.Dispose();
            _serverStream.Dispose();
        }
    }

    private sealed class DuplexStream : Stream
    {
        private readonly Stream _reader;
        private readonly Stream _writer;

        public DuplexStream(Stream reader, Stream writer)
        {
            _reader = reader;
            _writer = writer;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _writer.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => _writer.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => _reader.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _reader.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _writer.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => _writer.Write(buffer);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _writer.WriteAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _reader.Dispose();
                _writer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
