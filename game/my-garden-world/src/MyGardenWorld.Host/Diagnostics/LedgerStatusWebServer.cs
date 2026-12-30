using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Host;

/// <summary>
/// Renders ledger probe results as a read-only HTML page. All values are HTML-escaped; the page only
/// displays store names, file names, statuses and entry counts, never file contents.
/// </summary>
public static class LedgerStatusHtmlRenderer
{
    public static string Render(IReadOnlyList<LedgerStatusEntry> entries)
    {
        var valid = 0;
        var missing = 0;
        var invalid = 0;
        var error = 0;
        foreach (var entry in entries)
        {
            switch (entry.Status)
            {
                case "Valid": valid++; break;
                case "Missing": missing++; break;
                case "Invalid": invalid++; break;
                case "Error": error++; break;
            }
        }

        var builder = new StringBuilder();
        builder.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>Ledger status</title></head><body>\n");
        builder.Append("<h1>Ledger status</h1>\n");
        builder.Append("<p>summary ledgers=").Append(entries.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" valid=").Append(valid.ToString(CultureInfo.InvariantCulture))
            .Append(" missing=").Append(missing.ToString(CultureInfo.InvariantCulture))
            .Append(" invalid=").Append(invalid.ToString(CultureInfo.InvariantCulture))
            .Append(" error=").Append(error.ToString(CultureInfo.InvariantCulture)).Append("</p>\n");
        builder.Append("<table><thead><tr><th>Name</th><th>File</th><th>Status</th><th>Entries</th><th>Error</th></tr></thead><tbody>\n");
        foreach (var entry in entries)
        {
            builder.Append("<tr>");
            builder.Append("<td>").Append(WebUtility.HtmlEncode(entry.Name)).Append("</td>");
            builder.Append("<td>").Append(WebUtility.HtmlEncode(entry.FileName)).Append("</td>");
            builder.Append("<td>").Append(WebUtility.HtmlEncode(entry.Status)).Append("</td>");
            builder.Append("<td>").Append(entry.EntryCount?.ToString(CultureInfo.InvariantCulture) ?? "-").Append("</td>");
            builder.Append("<td>").Append(WebUtility.HtmlEncode(entry.Error ?? string.Empty)).Append("</td>");
            builder.Append("</tr>\n");
        }
        builder.Append("</tbody></table>\n</body></html>\n");
        return builder.ToString();
    }
}

/// <summary>
/// Renders ledger probe results as JSON: a <c>ledgers</c> array plus a <c>summary</c> object.
/// <c>entryCount</c> is JSON null when the probe could not obtain it.
/// </summary>
public static class LedgerStatusJsonRenderer
{
    public static string Render(IReadOnlyList<LedgerStatusEntry> entries)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("app", "my-garden-world-ledger-status");
            writer.WriteNumber("schema", 1);
            writer.WriteString("version", "1");
            writer.WritePropertyName("ledgers");
            writer.WriteStartArray();
            foreach (var entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("name", entry.Name);
                writer.WriteString("fileName", entry.FileName);
                writer.WriteString("status", entry.Status);
                if (entry.EntryCount is { } count)
                {
                    writer.WriteNumber("entryCount", count);
                }
                else
                {
                    writer.WriteNull("entryCount");
                }
                if (entry.Error is null)
                {
                    writer.WriteNull("error");
                }
                else
                {
                    writer.WriteString("error", entry.Error);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WritePropertyName("summary");
            writer.WriteStartObject();
            writer.WriteNumber("ledgers", entries.Count);
            writer.WriteNumber("valid", entries.Count(e => e.Status == "Valid"));
            writer.WriteNumber("missing", entries.Count(e => e.Status == "Missing"));
            writer.WriteNumber("invalid", entries.Count(e => e.Status == "Invalid"));
            writer.WriteNumber("error", entries.Count(e => e.Status == "Error"));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>
/// Read-only loopback status server (console-and-runtime.md C-01/C-15). Binds only
/// <c>http://127.0.0.1:{port}/</c>; there is no fallback to another address when the port is busy.
/// Serves <c>GET /</c> (HTML) and <c>GET /api/status</c> (JSON), each re-probing the state directory.
/// Requests whose <c>Host</c> header is not the loopback host are rejected with 403, non-GET with
/// 405 and unknown paths with 404. At most <c>MaxConcurrentRequests</c> handlers run at once;
/// a request arriving while every slot is busy is shed immediately with 503 instead of
/// queueing behind a blocked write. It never writes files and never sends game requests.
/// </summary>
public sealed class LedgerStatusWebServer : IDisposable
{
    private const int MaxProbeBodyBytes = 64 * 1024;
    private static readonly TimeSpan DefaultWriteTimeout = TimeSpan.FromSeconds(5);
    // Bounded concurrency for the accept loop: at most this many handlers run
    // at once. A request arriving while all slots are busy is shed immediately
    // with 503 instead of queueing behind a blocked write (see RunAsync).
    private const int MaxConcurrentRequests = 16;
    // Independent, small cap for shed (503) responses: a 503 write is
    // bounded by _writeTimeout like any other write, but unlike normal
    // handlers it must not create an unbounded number of tasks when the
    // main gate is saturated. When this gate is also full the request is
    // aborted immediately instead of spawning another task.
    private const int MaxServiceUnavailableResponses = 4;

    private readonly string _stateDirectory;
    private readonly int _port;
    private readonly TimeSpan _writeTimeout;
    private HttpListener? _listener;
    private readonly SemaphoreSlim _requestGate = new(MaxConcurrentRequests, MaxConcurrentRequests);
    private readonly SemaphoreSlim _unavailableGate = new(MaxServiceUnavailableResponses, MaxServiceUnavailableResponses);
    // Only truly active handler/503 tasks. The accept loop adds a task
    // before dispatching it; the task's own finally removes it under
    // _inFlightLock on completion, so completed tasks never linger here.
    // DrainInFlightAsync only snapshots this set when the loop exits.
    private readonly object _inFlightLock = new();
    private readonly HashSet<Task> _inFlight = new();
    private bool _disposed;

    public LedgerStatusWebServer(string stateDirectory, int port, TimeSpan? writeTimeout = null)
    {
        if (string.IsNullOrWhiteSpace(stateDirectory))
        {
            throw new ArgumentException("State directory is required.", nameof(stateDirectory));
        }
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }
        if (writeTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(writeTimeout), "Write timeout must be positive.");
        }
        _stateDirectory = stateDirectory;
        _port = port;
        _writeTimeout = writeTimeout ?? DefaultWriteTimeout;
    }

    public string Url => $"http://127.0.0.1:{_port.ToString(CultureInfo.InvariantCulture)}/";

    /// <summary>
    /// Probes whether a status server of this build already owns the loopback port (C-02 single
    /// instance). Ownership is confirmed by a 200 response from <c>/api/status</c> carrying a
    /// <c>summary</c> object; any other listener, error or timeout is reported as not ours.
    /// </summary>
    public static async Task<bool> IsOurServerRunningAsync(int port, CancellationToken cancellationToken = default)
    {
        if (port is < 1 or > 65535) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            using var client = new HttpClient();
            using var response = await client.GetAsync(
                $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/api/status",
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            // Never buffer an unbounded body: reject up front when Content-Length
            // already exceeds the cap, and stream-read at most the cap otherwise
            // (chunked responses have no Content-Length to check).
            if (response.Content.Headers.ContentLength is > MaxProbeBodyBytes) return false;
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > MaxProbeBodyBytes) return false;
                buffer.Write(chunk, 0, read);
            }
            using var doc = JsonDocument.Parse(buffer.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            return root.TryGetProperty("app", out var app) && app.ValueKind == JsonValueKind.String && app.GetString() == "my-garden-world-ledger-status"
                && root.TryGetProperty("schema", out var schema) && schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var schemaValue) && schemaValue == 1
                && root.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String && version.GetString() == "1"
                && root.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    public void Run(CancellationToken cancellationToken)
    {
        // Synchronous entry point kept for the Console host; the accept loop
        // itself is async (see RunAsync) so a stalled response write cannot
        // block GetContextAsync / the next request.
        RunAsync(cancellationToken).GetAwaiter().GetResult();
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listener is not null)
        {
            throw new InvalidOperationException("Server is already running.");
        }
        var listener = new HttpListener();
        _listener = listener;
        listener.Prefixes.Add(Url);
        listener.Start();
        using var registration = cancellationToken.Register(() => listener.Stop());
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    // GetContextAsync has no CancellationToken overload: cancellation
                    // stops the listener via the registration above, which surfaces
                    // here as HttpListenerException.
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (HttpListenerException)
                {
                    if (cancellationToken.IsCancellationRequested) break;
                    throw;
                }
                catch (OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested) break;
                    throw;
                }
                // Dispatch instead of awaiting: a handler stuck writing to a
                // client that never reads must not stop the next request from
                // being accepted. The semaphore attempt is non-blocking, so a
                // request arriving while all MaxConcurrentRequests slots are
                // busy is shed with 503 (also dispatched, not written inline)
                // instead of queueing behind a blocked write.
                if (!_requestGate.Wait(0, CancellationToken.None))
                {
                    if (!_unavailableGate.Wait(0, CancellationToken.None))
                    {
                        // Both gates are full: do not spawn a task for this
                        // rejection. Abort immediately; the response is
                        // already bounded by the fixed 503 body.
                        AbortResponse(context.Response);
                        continue;
                    }
                    DispatchServiceUnavailable(context);
                    continue;
                }
                DispatchHandler(context);
            }
        }
        finally
        {
            // Drain in-flight handlers (bounded: each handler's write is
            // bounded by _writeTimeout) before closing the listener, so a
            // response is not cut off mid-write by shutdown.
            try
            {
                await DrainInFlightAsync().ConfigureAwait(false);
            }
            finally
            {
                // Close even if draining faults: a non-timeout fault is
                // not swallowed here, it propagates out of RunAsync.
                listener.Close();
                _listener = null;
            }
        }
    }

    private void DispatchHandler(HttpListenerContext context)
    {
        Task? handled = null;
        handled = Task.Run(async () =>
        {
            try
            {
                await HandleAsync(context).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // HandleAsync already absorbs client faults; never let
                // a handler fault escape into the accept loop.
            }
            finally
            {
                // Remove before releasing the gate so a freed slot cannot
                // be reused while this task is still counted as active.
                // If the handler finished before the assignment above,
                // TrackInFlight's continuation removes it instead.
                if (handled is not null) RemoveInFlight(handled);
                _requestGate.Release();
            }
        }, CancellationToken.None);
        TrackInFlight(handled);
    }

    private void DispatchServiceUnavailable(HttpListenerContext context)
    {
        Task? shed = null;
        shed = Task.Run(async () =>
        {
            try
            {
                await WriteServiceUnavailableAsync(context).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // WriteServiceUnavailableAsync already absorbs write
                // faults; a shed request must never fault the accept loop.
            }
            finally
            {
                if (shed is not null) RemoveInFlight(shed);
                _unavailableGate.Release();
            }
        }, CancellationToken.None);
        TrackInFlight(shed);
    }

    private void TrackInFlight(Task task)
    {
        lock (_inFlightLock)
        {
            _inFlight.Add(task);
        }
        // Safety net for a task that completed before TrackInFlight ran
        // (its finally saw no identity yet): removal runs synchronously
        // on completion, and as a no-op when the finally already removed it.
        _ = task.ContinueWith(completed => RemoveInFlight(completed), TaskContinuationOptions.ExecuteSynchronously);
    }

    private void RemoveInFlight(Task task)
    {
        lock (_inFlightLock)
        {
            _inFlight.Remove(task);
        }
    }

    /// <summary>Lock-protected snapshot of the currently tracked in-flight tasks, for tests.</summary>
    internal Task[] SnapshotInFlight()
    {
        lock (_inFlightLock)
        {
            return _inFlight.ToArray();
        }
    }

    private async Task DrainInFlightAsync()
    {
        Task[] snapshot;
        lock (_inFlightLock)
        {
            snapshot = _inFlight.ToArray();
        }
        if (snapshot.Length == 0) return;
        var all = Task.WhenAll(snapshot);
        // Observe late faults even if the bounded wait below times out.
        _ = all.ContinueWith(
            static task => { _ = task.Exception; },
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        try
        {
            await all.WaitAsync(_writeTimeout + TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Timeout: proceed to close the listener. A non-timeout fault
            // is not caught here and propagates to RunAsync.
            // Remaining handlers are bounded by _writeTimeout and absorb
            // their own faults; their late exceptions are observed above.
            // Remaining tasks stay in _inFlight until their own finally
            // removes them; they are not cleared here.
        }
        foreach (var task in snapshot)
        {
            _ = task.Exception;
        }
    }

    private async Task WriteServiceUnavailableAsync(HttpListenerContext context)
    {
        try
        {
            await WriteAsync(context, 503, "text/plain; charset=utf-8", "Service unavailable: too many concurrent requests.\n").ConfigureAwait(false);
        }
        catch (Exception)
        {
            // WriteAsync already absorbs write faults; a shed request must
            // never fault the accept loop.
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            if (!IsLoopbackHost(request.Headers["Host"]))
            {
                await WriteAsync(context, 403, "text/plain; charset=utf-8", "Forbidden: non-loopback Host.\n").ConfigureAwait(false);
                return;
            }
            if (!string.Equals(request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await WriteAsync(context, 405, "text/plain; charset=utf-8", "Method not allowed.\n").ConfigureAwait(false);
                return;
            }
            var path = request.Url?.AbsolutePath;
            if (path is not ("/" or "/api/status"))
            {
                await WriteAsync(context, 404, "text/plain; charset=utf-8", "Not found.\n").ConfigureAwait(false);
                return;
            }
            var entries = LedgerStatusScanner.Scan(_stateDirectory);
            switch (path)
            {
                case "/":
                    await WriteAsync(context, 200, "text/html; charset=utf-8", LedgerStatusHtmlRenderer.Render(entries)).ConfigureAwait(false);
                    break;
                case "/api/status":
                    await WriteAsync(context, 200, "application/json; charset=utf-8", LedgerStatusJsonRenderer.Render(entries)).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception)
        {
            // A client disconnecting mid-request must not kill the listener loop.
        }
    }

    private bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var portText = _port.ToString(CultureInfo.InvariantCulture);
        var withPort = string.Equals(host, $"127.0.0.1:{portText}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, $"localhost:{portText}", StringComparison.OrdinalIgnoreCase);
        // Browsers omit the default port (80/443) from the Host header.
        var bare = _port is 80 or 443
            && (string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase));
        return withPort || bare;
    }

    private async Task WriteAsync(HttpListenerContext context, int statusCode, string contentType, string body)
    {
        var response = context.Response;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            response.StatusCode = statusCode;
            response.ContentType = contentType;
            response.ContentLength64 = bytes.LongLength;
            await WriteBoundedAsync(
                response.OutputStream,
                bytes,
                _writeTimeout,
                () => AbortResponse(response),
                () => { try { response.Close(); } catch (Exception) { /* response already gone */ } }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            AbortResponse(response);
        }
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> to <paramref name="output"/> bounded by
    /// <paramref name="timeout"/> via <c>WaitAsync</c> (the underlying stream may ignore
    /// a cancellation token, as <c>HttpResponseStream</c> does). On timeout or write
    /// fault <paramref name="onTimeoutOrFault"/> runs (the caller Aborts the response)
    /// and the original write task is observed so a late fault is not unobserved;
    /// on success <paramref name="onSuccess"/> runs (the caller Closes the response).
    /// </summary>
    public static async Task WriteBoundedAsync(Stream output, byte[] bytes, TimeSpan timeout, Action onTimeoutOrFault, Action onSuccess)
    {
        var writeTask = output.WriteAsync(bytes, 0, bytes.Length);
        try
        {
            await writeTask.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (Exception)
        {
            _ = writeTask.ContinueWith(
                static task => { _ = task.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            onTimeoutOrFault();
            return;
        }
        onSuccess();
    }

    private static void AbortResponse(HttpListenerResponse response)
    {
        try { response.Abort(); } catch (Exception) { /* response already gone */ }
    }

    public void Dispose()
    {
        _disposed = true;
        _listener?.Close();
        _listener = null;
        _requestGate.Dispose();
        _unavailableGate.Dispose();
    }
}
