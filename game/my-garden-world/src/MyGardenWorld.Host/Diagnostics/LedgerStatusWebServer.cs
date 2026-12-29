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
/// 405 and unknown paths with 404. It never writes files and never sends game requests.
/// </summary>
public sealed class LedgerStatusWebServer : IDisposable
{
    private readonly string _stateDirectory;
    private readonly int _port;
    private HttpListener? _listener;
    private bool _disposed;

    public LedgerStatusWebServer(string stateDirectory, int port)
    {
        if (string.IsNullOrWhiteSpace(stateDirectory))
        {
            throw new ArgumentException("State directory is required.", nameof(stateDirectory));
        }
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }
        _stateDirectory = stateDirectory;
        _port = port;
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
            using var response = await client.GetAsync($"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/api/status", timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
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
                    context = listener.GetContext();
                }
                catch (HttpListenerException)
                {
                    if (cancellationToken.IsCancellationRequested) break;
                    throw;
                }
                Handle(context);
            }
        }
        finally
        {
            listener.Close();
            _listener = null;
        }
    }

    private void Handle(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            if (!IsLoopbackHost(request.Headers["Host"]))
            {
                Write(context, 403, "text/plain; charset=utf-8", "Forbidden: non-loopback Host.\n");
                return;
            }
            if (!string.Equals(request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                Write(context, 405, "text/plain; charset=utf-8", "Method not allowed.\n");
                return;
            }
            var path = request.Url?.AbsolutePath;
            if (path is not ("/" or "/api/status"))
            {
                Write(context, 404, "text/plain; charset=utf-8", "Not found.\n");
                return;
            }
            var entries = LedgerStatusScanner.Scan(_stateDirectory);
            switch (path)
            {
                case "/":
                    Write(context, 200, "text/html; charset=utf-8", LedgerStatusHtmlRenderer.Render(entries));
                    break;
                case "/api/status":
                    Write(context, 200, "application/json; charset=utf-8", LedgerStatusJsonRenderer.Render(entries));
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

    private static void Write(HttpListenerContext context, int statusCode, string contentType, string body)
    {
        var response = context.Response;
        var bytes = Encoding.UTF8.GetBytes(body);
        response.StatusCode = statusCode;
        response.ContentType = contentType;
        response.ContentLength64 = bytes.LongLength;
        // A client that stops reading must not block the listener loop forever: bound the
        // response write to five seconds and drop the response on timeout.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            response.OutputStream.WriteAsync(bytes, 0, bytes.Length, timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Client stalled past the write timeout; the outer handler drops the request.
        }
        finally
        {
            try { response.Close(); } catch (Exception) { /* response already gone */ }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _listener?.Close();
        _listener = null;
    }
}
