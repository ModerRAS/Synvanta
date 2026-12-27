using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameWsRequestSessionTests
{
    private const string Split = GameWebSocketProtocol.MessageSplit;

    private static CancellationTokenSource CreateTimeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(15));
        return source;
    }

    private static async Task<JsonObject> ReadServerRequestAsync(WebSocket server, CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        var result = await server.ReceiveAsync(buffer.AsMemory(), cancellationToken);
        Assert.Equal(WebSocketMessageType.Text, result.MessageType);
        Assert.True(result.EndOfMessage);
        var messages = GameWebSocketProtocol.ParseIncomingMessages(Encoding.UTF8.GetString(buffer, 0, result.Count));
        var message = Assert.Single(messages);
        Assert.Equal("request", message["e"]!.GetValue<string>());
        return message;
    }

    private static string RequestKey(JsonObject message) =>
        message["d"]!["k"]!.GetValue<string>();

    private static string BuildResponse(string key, JsonNode? value)
    {
        var payload = new JsonObject { ["k"] = key };
        payload["v"] = value?.DeepClone();
        return new JsonObject { ["e"] = "response", ["d"] = payload }.ToJsonString();
    }

    private static async Task SendResponseAsync(
        WebSocket server,
        string key,
        JsonNode? value,
        CancellationToken cancellationToken)
    {
        var text = Split + BuildResponse(key, value);
        await server.SendAsync(Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, true, cancellationToken);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Condition was not met before the test deadline.");
            }

            await Task.Delay(20, cancellationToken);
        }
    }

    [Fact]
    public async Task RequestAsync_sends_signed_frame_and_returns_matching_decoded_payload_outcome()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        Assert.Equal(1, session.Start());

        var arg = JsonNode.Parse("""{"patchDay":null}""");
        var pending = session.RequestAsync("gs.sign.sign", arg, "tok", timeout.Token).AsTask();
        var requestMessage = await ReadServerRequestAsync(pair.Server, timeout.Token);
        var key = RequestKey(requestMessage);
        Assert.Equal("1", key);
        Assert.Equal("gs", requestMessage["d"]!["r"]!.GetValue<string>());
        Assert.Equal(GameRequestSigner.CreateParam("gs.sign.sign", arg, "tok").Sign,
            requestMessage["d"]!["p"]!["sign"]!.GetValue<string>());

        await SendResponseAsync(pair.Server, key, JsonNode.Parse("""{"ok":true,"value":10}"""), timeout.Token);
        var outcome = await pending;

        Assert.Equal(GameWsRequestStatus.Completed, outcome.Status);
        Assert.True(outcome.IsCompleted);
        Assert.Equal("1", outcome.Key);
        Assert.Null(outcome.Reason);
        Assert.NotNull(outcome.Response);
        Assert.True(outcome.Response.Payload["v"]!["ok"]!.GetValue<bool>());
        Assert.Equal(10, outcome.Response.Payload["v"]!["value"]!.GetValue<int>());
        Assert.Equal(1, session.Metrics.OutboundRequests);
        Assert.Equal(1, session.Metrics.MatchedResponses);
        await session.StopAsync();
    }

    [Fact]
    public async Task Concurrent_requests_complete_correctly_when_responses_arrive_out_of_order()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        session.Start();

        var first = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var second = session.RequestAsync("gs.sign.recvGradeRwd", JsonNode.Parse("""{"gradeIdx":0}"""), null, timeout.Token).AsTask();
        var messageA = await ReadServerRequestAsync(pair.Server, timeout.Token);
        var messageB = await ReadServerRequestAsync(pair.Server, timeout.Token);
        var keyA = RequestKey(messageA);
        var keyB = RequestKey(messageB);
        Assert.Equal(["1", "2"], new[] { keyA, keyB }.Order(StringComparer.Ordinal));

        await SendResponseAsync(pair.Server, "2", JsonNode.Parse("2"), timeout.Token);
        await SendResponseAsync(pair.Server, "1", JsonNode.Parse("1"), timeout.Token);

        var outcomeA = await first;
        var outcomeB = await second;
        Assert.Equal(GameWsRequestStatus.Completed, outcomeA.Status);
        Assert.Equal(GameWsRequestStatus.Completed, outcomeB.Status);
        Assert.Equal("1", outcomeA.Key);
        Assert.Equal(1, outcomeA.Response!.Payload["v"]!.GetValue<int>());
        Assert.Equal("2", outcomeB.Key);
        Assert.Equal(2, outcomeB.Response!.Payload["v"]!.GetValue<int>());
        await session.StopAsync();
    }

    [Fact]
    public async Task Timeout_resolves_unknown_ignores_late_response_and_next_request_still_uses_a_fresh_key()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(1));
        session.Start();

        var first = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var message = await ReadServerRequestAsync(pair.Server, timeout.Token);
        Assert.Equal("1", RequestKey(message));

        var timedOut = await first;

        Assert.Equal(GameWsRequestStatus.TimedOut, timedOut.Status);
        Assert.False(timedOut.IsCompleted);
        Assert.Equal("1", timedOut.Key);
        Assert.Null(timedOut.Response);
        Assert.Equal(1, session.Metrics.TimedOutRequests);
        Assert.Equal(0, session.Metrics.MatchedResponses);

        await SendResponseAsync(pair.Server, "1", JsonNode.Parse("10"), timeout.Token);
        await WaitUntilAsync(() => session.Metrics.LateOrDuplicateResponses == 1, timeout.Token);

        var second = session.RequestAsync("gs.sign.recvGradeRwd", JsonNode.Parse("""{"gradeIdx":0}"""), null, timeout.Token).AsTask();
        var nextMessage = await ReadServerRequestAsync(pair.Server, timeout.Token);
        Assert.Equal("2", RequestKey(nextMessage));
        await SendResponseAsync(pair.Server, "2", JsonNode.Parse("20"), timeout.Token);
        var completed = await second;
        Assert.Equal(GameWsRequestStatus.Completed, completed.Status);
        Assert.Equal(20, completed.Response!.Payload["v"]!.GetValue<int>());
        await session.StopAsync();
    }

    [Fact]
    public async Task Peer_close_resolves_pending_as_disconnected_and_rejects_new_requests()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        session.Start();
        var pending = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var message = await ReadServerRequestAsync(pair.Server, timeout.Token);

        await pair.Server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);
        var outcome = await pending;

        Assert.Equal(GameWsRequestStatus.Disconnected, outcome.Status);
        Assert.Equal(RequestKey(message), outcome.Key);
        Assert.Null(outcome.Response);
        Assert.False(session.IsActive);

        var afterClose = await session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token);
        Assert.Equal(GameWsRequestStatus.Disconnected, afterClose.Status);
        Assert.Equal(string.Empty, afterClose.Key);
        Assert.Equal(1, session.Metrics.OutboundRequests);
        await session.StopAsync();
    }

    [Fact]
    public async Task Malformed_inbound_chunk_is_counted_without_breaking_later_matching_response()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        session.Start();
        var pending = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var message = await ReadServerRequestAsync(pair.Server, timeout.Token);
        var key = RequestKey(message);

        var text = Split + "{broken" + Split + BuildResponse(key, JsonNode.Parse("5"));
        await pair.Server.SendAsync(Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        var outcome = await pending;

        Assert.Equal(GameWsRequestStatus.Completed, outcome.Status);
        Assert.Equal(5, outcome.Response!.Payload["v"]!.GetValue<int>());
        Assert.Equal(1, session.Metrics.MalformedChunks);
        Assert.Equal(1, session.Metrics.MatchedResponses);
        await session.StopAsync();
    }

    [Fact]
    public async Task Cancelled_token_before_send_consumes_no_request_key_or_network_write()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        session.Start();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var skipped = await session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, cancelled.Token);

        Assert.Equal(GameWsRequestStatus.CancelledBeforeSend, skipped.Status);
        Assert.Equal(string.Empty, skipped.Key);
        Assert.Null(skipped.Response);
        Assert.Equal(0, session.Metrics.OutboundRequests);

        var pending = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var message = await ReadServerRequestAsync(pair.Server, timeout.Token);
        Assert.Equal("1", RequestKey(message));
        await SendResponseAsync(pair.Server, "1", JsonNode.Parse("1"), timeout.Token);
        Assert.Equal(GameWsRequestStatus.Completed, (await pending).Status);
        await session.StopAsync();
    }

    [Fact]
    public async Task StopAsync_completes_inflight_requests_as_disconnected_without_retrying()
    {
        await using var pair = LoopbackWebSocketPair.Create();
        using var timeout = CreateTimeout();
        var session = new GameWsRequestSession(pair.Client, TimeSpan.FromSeconds(5));
        session.Start();
        var pending = session.RequestAsync("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null, timeout.Token).AsTask();
        var message = await ReadServerRequestAsync(pair.Server, timeout.Token);

        await session.StopAsync();
        var outcome = await pending;

        Assert.Equal(GameWsRequestStatus.Disconnected, outcome.Status);
        Assert.Equal(RequestKey(message), outcome.Key);
        Assert.Null(outcome.Response);
        Assert.False(session.IsActive);
        Assert.Equal(1, session.Metrics.OutboundRequests);
        Assert.Equal(0, session.Metrics.MatchedResponses);
    }
}
