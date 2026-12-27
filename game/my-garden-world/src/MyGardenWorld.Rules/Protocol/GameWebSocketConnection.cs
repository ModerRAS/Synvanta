using System.Buffers;
using System.Net.WebSockets;
using System.Text;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>
/// Thin text-message wrapper around a single WebSocket. It reassembles fragmented text messages,
/// enforces a size limit, rejects binary/invalid UTF-8 payloads, and serializes sends. It carries no
/// authentication, login or game writes itself; callers must apply session and authorization policy.
/// </summary>
public sealed class GameWebSocketConnection : IAsyncDisposable
{
    public const int DefaultMaxMessageBytes = 16 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly WebSocket _socket;
    private readonly int _maxMessageBytes;
    private readonly byte[] _receiveBuffer = new byte[8192];
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _receiveLock = new(1, 1);

    public GameWebSocketConnection(WebSocket socket, int maxMessageBytes = DefaultMaxMessageBytes)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        _maxMessageBytes = maxMessageBytes;
    }

    public WebSocketState State => _socket.State;

    public WebSocketCloseStatus? CloseStatus => _socket.CloseStatus;

    /// <summary>Production connector using ClientWebSocket and default TLS validation. Not used by offline tests.</summary>
    public static async ValueTask<GameWebSocketConnection> ConnectAsync(
        Uri uri,
        int maxMessageBytes = DefaultMaxMessageBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            return new GameWebSocketConnection(socket, maxMessageBytes);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async ValueTask SendTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.UTF8.GetBytes(text);
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_socket.State != WebSocketState.Open)
            {
                throw new InvalidOperationException("The WebSocket is not open for sending.");
            }

            await _socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>Returns one complete text message, or null when the peer closes the connection.</summary>
    public async ValueTask<string?> ReceiveTextAsync(CancellationToken cancellationToken = default)
    {
        await _receiveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var message = new ArrayBufferWriter<byte>();
            while (true)
            {
                var result = await _socket.ReceiveAsync(_receiveBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await AcknowledgeCloseAsync(cancellationToken).ConfigureAwait(false);
                    return null;
                }

                if (result.MessageType != WebSocketMessageType.Text)
                {
                    throw new InvalidDataException("Only WebSocket text messages are accepted.");
                }

                if (result.Count == 0 && result.EndOfMessage && message.WrittenCount == 0)
                {
                    return string.Empty;
                }

                if (message.WrittenCount + result.Count > _maxMessageBytes)
                {
                    throw new InvalidDataException($"WebSocket text message exceeds {_maxMessageBytes} bytes.");
                }

                message.Write(_receiveBuffer.AsSpan(0, result.Count));
                if (result.EndOfMessage)
                {
                    try
                    {
                        return StrictUtf8.GetString(message.WrittenSpan);
                    }
                    catch (DecoderFallbackException exception)
                    {
                        throw new InvalidDataException("WebSocket text message is not valid UTF-8.", exception);
                    }
                }
            }
        }
        finally
        {
            _receiveLock.Release();
        }
    }

    public async ValueTask CloseAsync(CancellationToken cancellationToken = default)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "client closing", cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private async ValueTask AcknowledgeCloseAsync(CancellationToken cancellationToken)
    {
        if (_socket.State == WebSocketState.CloseReceived)
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken).ConfigureAwait(false);
        }
    }
}
