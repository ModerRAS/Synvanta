using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Game.Tests.Runner;

/// <summary>Real loopback WebSocket fake for the game protocol over a raw TcpListener:
/// manual RFC 6455 handshake, masked-frame decoding, sign-validated request handling and
/// mini-key v/d/m response envelopes. Knobs exercise drops, timeouts, duplicates and late replies.</summary>
public sealed class FakeGameWebSocketServer : IAsyncDisposable
{
    private static readonly byte[] MagicGuid = Encoding.ASCII.GetBytes("258EAFA5-E914-47DA-95CA-C5AB0DC85B11");
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _connectionTasks = new();
    private readonly List<(string Iface, string Key, bool SignValid)> _received = new();
    private readonly object _gate = new();
    private int _dropFirstLogin;
    private int _duplicateLazySync;
    private TimeSpan _lazySyncDelay;
    private bool _malformedFirst;

    public Uri Endpoint { get; }
    public IReadOnlyList<(string Iface, string Key, bool SignValid)> Received
    {
        get { lock (_gate) return _received.ToArray(); }
    }
    public JsonObject LoginValue { get; set; } = new() { ["0"] = "Garden", ["1"] = 3 };
    public string LoginSchema { get; set; } = "G.TestSnapshot";
    public JsonObject LazySyncValue { get; set; } = new() { ["0"] = "Garden2", ["1"] = 4 };
    public JsonNode? LazySyncOverride { get; set; }
    public string LazySyncSchema { get; set; } = "G.TestSync";
    // Raw JSON text for the response envelope's d field. Null keeps the normal encoded schema;
    // empty omits d entirely; any other text is parsed and sent verbatim (null, number, string,
    // malformed integer array, ...).
    public string? LoginDRawJson { get; set; }
    public string? LazySyncDRawJson { get; set; }

    public FakeGameWebSocketServer(bool dropFirstLogin = false, bool duplicateLazySync = false, TimeSpan? lazySyncDelay = null, bool malformedFirst = false)
    {
        _dropFirstLogin = dropFirstLogin ? 1 : 0;
        _duplicateLazySync = duplicateLazySync ? 1 : 0;
        _lazySyncDelay = lazySyncDelay ?? TimeSpan.Zero;
        _malformedFirst = malformedFirst;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Endpoint = new Uri($"ws://127.0.0.1:{port}/ws");
        _ = AcceptLoopAsync();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false); }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or InvalidOperationException or ObjectDisposedException)
            { return; }
            lock (_gate) _connectionTasks.Add(HandleConnectionAsync(client));
        }
    }

    private async Task HandleConnectionAsync(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            if (!await HandshakeAsync(stream).ConfigureAwait(false)) return;
            while (!_cts.IsCancellationRequested)
            {
                var text = await ReceiveTextAsync(stream).ConfigureAwait(false);
                if (text is null) return;
                if (_malformedFirst)
                {
                    _malformedFirst = false;
                    await SendTextAsync(stream, "this is not json").ConfigureAwait(false);
                    continue;
                }
                var responses = await BuildResponsesAsync(text).ConfigureAwait(false);
                if (responses is null) return;
                foreach (var response in responses)
                    await SendTextAsync(stream, response).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or InvalidOperationException)
        {
        }
        finally
        {
            client.Close();
        }
    }

    private static async Task<bool> HandshakeAsync(NetworkStream stream)
    {
        var buffer = new byte[4096];
        var request = new StringBuilder();
        var length = 0;
        while (request.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
        {
            length = await stream.ReadAsync(buffer.AsMemory(), default).ConfigureAwait(false);
            if (length == 0) return false;
            request.Append(Encoding.ASCII.GetString(buffer, 0, length));
            if (request.Length > 16 * 1024) return false;
        }
        string? key = null;
        foreach (var line in request.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                key = line["Sec-WebSocket-Key:".Length..].Trim();
        }
        if (key is null) return false;
        // RFC 6455 mandates SHA1 for the handshake accept value; this is protocol compliance, not security.
#pragma warning disable CA5350
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key).Concat(MagicGuid).ToArray()));
#pragma warning restore CA5350
        var response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
        var bytes = Encoding.ASCII.GetBytes(response);
        await stream.WriteAsync(bytes.AsMemory(), default).ConfigureAwait(false);
        return true;
    }

    private static async Task<string?> ReceiveTextAsync(NetworkStream stream)
    {
        var first = new byte[2];
        if (!await ReadExactAsync(stream, first).ConfigureAwait(false)) return null;
        var fin = (first[0] & 0x80) != 0;
        var opcode = first[0] & 0x0F;
        var masked = (first[1] & 0x80) != 0;
        long length = first[1] & 0x7F;
        if (length == 126)
        {
            var ext = new byte[2];
            if (!await ReadExactAsync(stream, ext).ConfigureAwait(false)) return null;
            length = (ext[0] << 8) | ext[1];
        }
        else if (length == 127)
        {
            var ext = new byte[8];
            if (!await ReadExactAsync(stream, ext).ConfigureAwait(false)) return null;
            length = 0;
            foreach (var b in ext) length = (length << 8) | b;
        }
        if (length > 16 * 1024 * 1024) return null;
        byte[] mask = Array.Empty<byte>();
        if (masked)
        {
            mask = new byte[4];
            if (!await ReadExactAsync(stream, mask).ConfigureAwait(false)) return null;
        }
        var payload = new byte[length];
        if (!await ReadExactAsync(stream, payload).ConfigureAwait(false)) return null;
        if (masked)
            for (var i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];
        if (opcode == 8) return null;
        if (!fin) return null;
        return Encoding.UTF8.GetString(payload);
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), default).ConfigureAwait(false);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    private static async Task SendTextAsync(NetworkStream stream, string text)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        var header = new List<byte> { (byte)(0x80 | 1) };
        if (payload.Length < 126) header.Add((byte)payload.Length);
        else if (payload.Length < 65536)
        {
            header.Add(126);
            header.Add((byte)(payload.Length >> 8));
            header.Add((byte)payload.Length);
        }
        else
        {
            header.Add(127);
            for (var shift = 56; shift >= 0; shift -= 8) header.Add((byte)(payload.Length >> shift));
        }
        var frame = header.Concat(payload).ToArray();
        await stream.WriteAsync(frame.AsMemory(), default).ConfigureAwait(false);
    }

    private async ValueTask<IReadOnlyList<string>?> BuildResponsesAsync(string text)
    {
        var body = text.StartsWith(GameRequestSigner.MessageSplit, StringComparison.Ordinal) ? text[GameRequestSigner.MessageSplit.Length..] : text;
        JsonObject? message = null;
        try { message = JsonNode.Parse(body) as JsonObject; } catch (JsonException) { return null; }
        if (message?["e"]?.GetValue<string>() != "request") return null;
        var envelope = message["d"] as JsonObject;
        if (envelope is null) return null;
        var key = envelope["k"]?.GetValue<string>();
        var route = envelope["r"]?.GetValue<string>();
        var param = envelope["p"] as JsonObject;
        if (key is null || route is null || param is null) return null;
        JsonNode? decoded;
        try { decoded = JsonNode.Parse(GameTextCodec.Decode(param["a"]?.GetValue<string>() ?? string.Empty)); }
        catch (Exception exception) when (exception is JsonException or FormatException or DecoderFallbackException) { return null; }
        if (decoded is not JsonArray parts || parts.Count < 3) return null;
        var action = parts[0]?.GetValue<string>();
        var arg = parts[1];
        var token = parts[2]?.GetValue<string>();
        if (action is null) return null;
        var iface = route + "." + action;
        var expected = GameRequestSigner.CreateParam(iface, arg, token);
        var signValid = string.Equals(param["sign"]?.GetValue<string>(), expected.Sign, StringComparison.Ordinal);
        lock (_gate) _received.Add((iface, key, signValid));
        if (iface == "gs.index.login" && Interlocked.Exchange(ref _dropFirstLogin, 0) == 1)
            return null;
        if (iface == "gs.usr.lazySync" && _lazySyncDelay > TimeSpan.Zero)
            await Task.Delay(_lazySyncDelay, _cts.Token).ConfigureAwait(false);
        var envelopeOut = new JsonObject
        {
            ["k"] = key,
            ["v"] = iface == "gs.index.login" ? LoginValue.DeepClone() : LazySyncOverride?.DeepClone() ?? LazySyncValue.DeepClone(),
            ["m"] = 0,
            ["r"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["t"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        var dRaw = iface == "gs.index.login" ? LoginDRawJson : LazySyncDRawJson;
        if (dRaw is not null)
        {
            if (dRaw.Length > 0) envelopeOut["d"] = JsonNode.Parse(dRaw);
            // empty raw omits d entirely
        }
        else envelopeOut["d"] = GameTextCodec.Encode(iface == "gs.index.login" ? LoginSchema : LazySyncSchema);
        var responseText = new JsonObject { ["e"] = "response", ["d"] = envelopeOut }.ToJsonString();
        if (iface == "gs.usr.lazySync" && Interlocked.Exchange(ref _duplicateLazySync, 0) == 1)
            return new[] { responseText, responseText };
        return new[] { responseText };
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { await Task.WhenAll(_connectionTasks).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        _cts.Dispose();
    }
}
