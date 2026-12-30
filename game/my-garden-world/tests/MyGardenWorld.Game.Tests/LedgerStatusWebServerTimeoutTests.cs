using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class LedgerStatusWebServerTimeoutTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mygardenworld-webserver-timeout-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task WriteBoundedAsync_AbortsOnTimeout_AndReturnsPromptly_ForBlockingStream()
    {
        var stream = new BlockingWriteStream();
        var aborted = 0;
        var closed = 0;
        var started = DateTimeOffset.UtcNow;
        await LedgerStatusWebServer.WriteBoundedAsync(
            stream,
            Encoding.UTF8.GetBytes("hello"),
            TimeSpan.FromMilliseconds(200),
            () => aborted++,
            () => closed++);
        var elapsed = DateTimeOffset.UtcNow - started;
        Assert.Equal(1, aborted);
        Assert.Equal(0, closed);
        Assert.True(elapsed >= TimeSpan.FromMilliseconds(150), $"elapsed {elapsed} should wait for the timeout");
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"elapsed {elapsed} should not wait for the blocked write");
        // Release the blocked write only after the timeout path has returned:
        // the loop is free while the original task settles, and its late fault
        // (if any) is observed by the continuation, not left unobserved.
        stream.Release();
        await stream.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WriteBoundedAsync_AbortsOnWriteFault_AndReturnsPromptly()
    {
        var stream = new BlockingWriteStream();
        var aborted = 0;
        var closed = 0;
        var write = LedgerStatusWebServer.WriteBoundedAsync(
            stream,
            Encoding.UTF8.GetBytes("hello"),
            TimeSpan.FromSeconds(30),
            () => aborted++,
            () => closed++);
        await Task.Delay(50);
        stream.Fault(new IOException("simulated write fault"));
        // Bounded: the 30 second write timeout must not let this test hang.
        await write.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, aborted);
        Assert.Equal(0, closed);
    }

    [Fact]
    public async Task WriteBoundedAsync_ClosesOnlyOnSuccessfulWrite()
    {
        using var stream = new MemoryStream();
        var aborted = 0;
        var closed = 0;
        await LedgerStatusWebServer.WriteBoundedAsync(
            stream,
            Encoding.UTF8.GetBytes("ok"),
            TimeSpan.FromSeconds(5),
            () => aborted++,
            () => closed++);
        Assert.Equal(0, aborted);
        Assert.Equal(1, closed);
        Assert.Equal("ok", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task Server_HandlesNextRequestAfterNonReadingClient_WithinFiveSeconds()
    {
        var port = PickFreePort();
        using var server = new LedgerStatusWebServer(_directory, port, TimeSpan.FromMilliseconds(300));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = Task.Run(() => server.RunAsync(cts.Token), cts.Token);
        // A raw client that sends the request and then never reads the response.
        using var raw = new TcpClient();
        raw.ReceiveBufferSize = 1024;
        await raw.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        var request = $"GET /api/status HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n";
        var requestBytes = Encoding.ASCII.GetBytes(request);
        await raw.GetStream().WriteAsync(requestBytes, cts.Token);
        await Task.Delay(1000, cts.Token);
        var started = DateTimeOffset.UtcNow;
        using var client = new HttpClient();
        using var response = await client.GetAsync(server.Url + "api/status", cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(5), "next request must be handled within 5 seconds");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
        Assert.Equal("my-garden-world-ledger-status", doc.RootElement.GetProperty("app").GetString());
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Server_HandlesNormalRequestWhileNonReadingClientIsStillBlocked()
    {
        var port = PickFreePort();
        // Long write timeout: if the accept loop awaited the first handler,
        // the second request would be queued behind a write that can only
        // finish (by abort) after this timeout.
        using var server = new LedgerStatusWebServer(_directory, port, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = Task.Run(() => server.RunAsync(cts.Token), cts.Token);
        using var raw = new TcpClient();
        raw.ReceiveBufferSize = 1024;
        await raw.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        var request = $"GET /api/status HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n";
        await raw.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request), cts.Token);
        // Give the server time to accept and start the (blocked) first handler.
        await Task.Delay(500, cts.Token);
        var started = DateTimeOffset.UtcNow;
        using var client = new HttpClient();
        using var response = await client.GetAsync(server.Url + "api/status", cts.Token);
        var elapsed = DateTimeOffset.UtcNow - started;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"normal request took {elapsed} while the first client was still not reading; it must not queue behind the blocked write");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
        Assert.Equal("my-garden-world-ledger-status", doc.RootElement.GetProperty("app").GetString());
        Assert.True(raw.Connected, "the slow client must still be open when the normal request completed");
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Server_Returns503ImmediatelyWhenConcurrencyCapIsSaturated()
    {
        var port = PickFreePort();
        // 16 is LedgerStatusWebServer's concurrency cap: saturate it with
        // non-reading clients whose writes stay blocked, then a normal
        // request must be shed with 503 instead of queueing.
        using var server = new LedgerStatusWebServer(_directory, port, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = Task.Run(() => server.RunAsync(cts.Token), cts.Token);
        var slowClients = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 16; i++)
            {
                var raw = new TcpClient();
                raw.ReceiveBufferSize = 1024;
                await raw.ConnectAsync(IPAddress.Loopback, port, cts.Token);
                var request = $"GET /api/status HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n";
                await raw.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request), cts.Token);
                slowClients.Add(raw);
            }
            // Give the server time to accept all 16 and start their handlers.
            await Task.Delay(1000, cts.Token);
            var started = DateTimeOffset.UtcNow;
            using var client = new HttpClient();
            using var response = await client.GetAsync(server.Url + "api/status", cts.Token);
            var elapsed = DateTimeOffset.UtcNow - started;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(elapsed < TimeSpan.FromSeconds(2), $"503 took {elapsed}; shedding must not queue behind blocked writes");
        }
        finally
        {
            foreach (var raw in slowClients) raw.Dispose();
        }
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Probe_RejectsOversizedContentLengthWithoutReadingBody()
    {
        var port = PickFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var cts = new CancellationTokenSource();
        using var registration = cts.Token.Register(() => listener.Stop());
        var serve = Task.Run(() =>
        {
            try
            {
                var context = listener.GetContext();
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = 100 * 1024;
                var bytes = Encoding.ASCII.GetBytes(new string('x', 100 * 1024));
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
            }
            catch (HttpListenerException) { }
        });
        var started = DateTimeOffset.UtcNow;
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        Assert.True(DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(3), "oversized Content-Length must be rejected from headers");
        cts.Cancel();
        await serve.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Probe_RejectsChunkedOversizedNonObjectBody_WithoutBufferingItAll()
    {
        var port = PickFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var cts = new CancellationTokenSource();
        using var registration = cts.Token.Register(() => listener.Stop());
        var serve = Task.Run(() =>
        {
            try
            {
                var context = listener.GetContext();
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json; charset=utf-8";
                // No Content-Length: chunked. Body exceeds the 64 KiB cap and is not an object.
                var chunk = Encoding.ASCII.GetBytes(new string('x', 8192));
                for (var i = 0; i < 20; i++) context.Response.OutputStream.Write(chunk, 0, chunk.Length);
                context.Response.Close();
            }
            catch (HttpListenerException) { }
        });
        var started = DateTimeOffset.UtcNow;
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        Assert.True(DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(5), "oversized chunked body must be rejected at the cap");
        cts.Cancel();
        await serve.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Probe_ReturnsFalseWhenBodyStalls_PastProbeTimeout()
    {
        var port = PickFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var cts = new CancellationTokenSource();
        using var registration = cts.Token.Register(() => listener.Stop());
        var serve = Task.Run(async () =>
        {
            try
            {
                var context = listener.GetContext();
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = 1024;
                var bytes = Encoding.UTF8.GetBytes("{");
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.OutputStream.Flush();
                // Hold the body open well past the probe's 1 second timeout.
                await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
                context.Response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or OperationCanceledException) { }
        });
        var started = DateTimeOffset.UtcNow;
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        var elapsed = DateTimeOffset.UtcNow - started;
        Assert.True(elapsed >= TimeSpan.FromMilliseconds(500), $"elapsed {elapsed} should wait for the probe timeout");
        Assert.True(elapsed < TimeSpan.FromSeconds(5), $"elapsed {elapsed} should not hang on a stalled body");
        cts.Cancel();
        await serve.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Server_RemovesCompletedRequestsFromInFlightTracking()
    {
        var port = PickFreePort();
        using var server = new LedgerStatusWebServer(_directory, port, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = Task.Run(() => server.RunAsync(cts.Token), cts.Token);
        using var client = new HttpClient();
        for (var i = 0; i < 25; i++)
        {
            using var response = await client.GetAsync(server.Url + "api/status", cts.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        // Completed handlers must be removed from the active set, not
        // retained as completed Tasks: the count must settle at zero.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (GetInFlightCount(server) != 0 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(25, cts.Token);
        }
        Assert.Equal(0, GetInFlightCount(server));
        Assert.Empty(GetInFlightTasks(server));
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Server_InFlightTrackingStaysBoundedWhen503RequestsExceedUnavailableCap()
    {
        var port = PickFreePort();
        // 16 normal slots + 4 independent 503 slots; everything beyond
        // that must be aborted without spawning a task.
        using var server = new LedgerStatusWebServer(_directory, port, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = Task.Run(() => server.RunAsync(cts.Token), cts.Token);
        var slowClients = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 16 + 40; i++)
            {
                var raw = new TcpClient();
                raw.ReceiveBufferSize = 1024;
                await raw.ConnectAsync(IPAddress.Loopback, port, cts.Token);
                var request = $"GET /api/status HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n";
                await raw.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request), cts.Token);
                slowClients.Add(raw);
            }
            // Give the accept loop time to dispatch, shed and abort the excess.
            await Task.Delay(1500, cts.Token);
            var inFlight = GetInFlightCount(server);
            Assert.True(inFlight <= 16 + 4, $"in-flight {inFlight} exceeds the 16+4 bound");
        }
        finally
        {
            foreach (var raw in slowClients) raw.Dispose();
        }
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static int PickFreePort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private static Task[] GetInFlightTasks(object server)
    {
        var field = typeof(LedgerStatusWebServer).GetField("_inFlight", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        var value = field.GetValue(server);
        Assert.NotNull(value);
        Assert.True(value is IEnumerable, "_inFlight must be enumerable for the active-task count");
        return ((IEnumerable)value).Cast<Task>().ToArray();
    }

    private static int GetInFlightCount(object server) => GetInFlightTasks(server).Length;

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}

/// <summary>WriteAsync blocks until <see cref="Release"/> or <see cref="Fault"/> is called.</summary>
internal sealed class BlockingWriteStream : Stream
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Completion => _completion.Task;

    public void Release() => _completion.TrySetResult();
    public void Fault(Exception exception) => _completion.TrySetException(exception);

    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => _completion.Task;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        => new ValueTask(_completion.Task);
}
