using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class LedgerStatusWebServerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mygardenworld-webserver-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ApiStatus_ReturnsCatalogJson_WhenDirectoryEmpty()
    {
        using var server = new LedgerStatusWebServer(_directory, PickFreePort());
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => server.Run(cts.Token), cts.Token);
        using var client = new HttpClient();
        using var response = await WaitForServerAsync(client, server.Url + "api/status", cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        var body = await response.Content.ReadAsStringAsync(cts.Token);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("my-garden-world-ledger-status", doc.RootElement.GetProperty("app").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("schema").GetInt32());
        Assert.Equal("1", doc.RootElement.GetProperty("version").GetString());
        var expected = LedgerCatalog.Probeable.Count;
        Assert.Equal(expected, doc.RootElement.GetProperty("ledgers").GetArrayLength());
        Assert.Equal(expected, doc.RootElement.GetProperty("summary").GetProperty("ledgers").GetInt32());
        Assert.Equal(expected, doc.RootElement.GetProperty("summary").GetProperty("missing").GetInt32());
        var reportedNames = doc.RootElement.GetProperty("ledgers").EnumerateArray()
            .Select(entry => entry.GetProperty("name").GetString()).ToArray();
        Assert.Equal(LedgerCatalog.Probeable.Select(entry => entry.DisplayName).ToArray(), reportedNames);
        Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("valid").GetInt32());
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Root_ReturnsHtmlStatusPage()
    {
        using var server = new LedgerStatusWebServer(_directory, PickFreePort());
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => server.Run(cts.Token), cts.Token);
        using var client = new HttpClient();
        using var response = await WaitForServerAsync(client, server.Url, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(cts.Token);
        Assert.Contains("<table>", body, StringComparison.Ordinal);
        Assert.Contains("summary ledgers=" + LedgerCatalog.Probeable.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), body, StringComparison.Ordinal);
        Assert.Contains("YzCallAttempt", body, StringComparison.Ordinal);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task NonLoopbackHost_Returns403_AndUnknownPathReturns404()
    {
        using var server = new LedgerStatusWebServer(_directory, PickFreePort());
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => server.Run(cts.Token), cts.Token);
        using var client = new HttpClient();
        using var warm = await WaitForServerAsync(client, server.Url, cts.Token);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        using var evil = new HttpRequestMessage(HttpMethod.Get, server.Url);
        evil.Headers.Host = "evil.example";
        using var forbidden = await client.SendAsync(evil, cts.Token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var notFound = await client.GetAsync(server.Url + "nope", cts.Token);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        using var post = await client.PostAsync(server.Url, new StringContent(string.Empty), cts.Token);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Probe_ReportsTrueOnlyWhenOurServerOwnsPort()
    {
        var port = PickFreePort();
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        using var server = new LedgerStatusWebServer(_directory, port);
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => server.Run(cts.Token), cts.Token);
        using var client = new HttpClient();
        using var warm = await WaitForServerAsync(client, server.Url, cts.Token);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        Assert.True(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        cts.Cancel();
        await run;
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
    }

    [Fact]
    public async Task Probe_RejectsThirdPartyListenerReturningOnlySummaryOrNonObjectJson()
    {
        var port = PickFreePort();
        var body = "[]";
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var cts = new CancellationTokenSource();
        using var registration = cts.Token.Register(() => listener.Stop());
        var serve = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = listener.GetContext();
                }
                catch (HttpListenerException)
                {
                    break;
                }
                var bytes = System.Text.Encoding.UTF8.GetBytes(body);
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = bytes.LongLength;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
            }
        });
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        body = "{\"summary\":{}}";
        Assert.False(await LedgerStatusWebServer.IsOurServerRunningAsync(port));
        cts.Cancel();
        await serve;
    }

    private static async Task<HttpResponseMessage> WaitForServerAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (true)
        {
            try
            {
                return await client.GetAsync(url, cancellationToken);
            }
            catch (HttpRequestException) when (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(50, cancellationToken);
            }
        }
    }

    private static int PickFreePort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
