using System.IO.Pipelines;
using System.Net.WebSockets;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

internal sealed class LoopbackWebSocketPair : IAsyncDisposable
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

    private LoopbackWebSocketPair(int maxMessageBytes)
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

    public static LoopbackWebSocketPair Create(int maxMessageBytes = GameWebSocketConnection.DefaultMaxMessageBytes) =>
        new(maxMessageBytes);

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        _serverSocket.Dispose();
        _clientStream.Dispose();
        _serverStream.Dispose();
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
