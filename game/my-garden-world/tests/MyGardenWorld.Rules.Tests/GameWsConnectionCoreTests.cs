using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameWsConnectionCoreTests
{
    private const string Split = GameWebSocketProtocol.MessageSplit;

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    private static string Response(int key, int value) => Split + new JsonObject
    {
        ["e"] = "response",
        ["d"] = new JsonObject { ["k"] = key.ToString(CultureInfo.InvariantCulture), ["v"] = value },
    }.ToJsonString();

    [Fact]
    public void Correlates_response_keys_and_reports_malformed_unknown_and_duplicate_frames_as_diagnostics()
    {
        var clock = new ManualClock();
        var core = new GameWsConnectionCore(TimeSpan.FromSeconds(5), clock);
        var opened = core.OpenConnection();
        Assert.Equal(1, opened.ConnectionId);
        Assert.Empty(opened.Abandoned);
        Assert.True(core.IsConnected);

        var arg = JsonNode.Parse("""{"patchDay":null}""");
        var first = core.CreateRequest("gs.sign.sign", arg, null);
        var second = core.CreateRequest("gs.sign.recvGradeRwd", JsonNode.Parse("""{"gradeIdx":0}"""), "tok");

        Assert.Equal(1, first.ConnectionId);
        Assert.Equal("1", first.Key);
        Assert.Equal(clock.GetUtcNow(), first.SentAt);
        Assert.Equal(GameRequestSigner.CreateWebSocketRequest("1", "gs.sign.sign", arg, null), first.Frame);
        Assert.Equal("2", second.Key);
        Assert.Equal(2, core.Metrics.OutboundRequests);

        var text = Split
            + Response(2, 70).Split(Split)[1]
            + Split + "{broken"
            + Split + "[]"
            + Split + Response(1, 10).Split(Split)[1]
            + Split + Response(99, 5).Split(Split)[1]
            + Split + Response(1, 10).Split(Split)[1];

        var received = core.ReceiveText(opened.ConnectionId, text);

        Assert.Equal(["2", "1"], received.Responses.Select(response => response.Request.Key));
        Assert.Equal(70, received.Responses[0].Payload.Payload["v"]!.GetValue<int>());
        Assert.Equal(10, received.Responses[1].Payload.Payload["v"]!.GetValue<int>());
        Assert.Equal(1, received.MalformedChunks);
        Assert.Equal(1, received.NonObjectChunks);
        Assert.Equal(1, received.UnknownKeyResponses);
        Assert.Equal(1, received.LateOrDuplicateResponses);
        Assert.Equal(0, received.LateConnectionFrames);

        var after = core.ReceiveText(opened.ConnectionId, Response(1, 10));
        Assert.Empty(after.Responses);
        Assert.Equal(1, after.LateOrDuplicateResponses);

        var metrics = core.Metrics;
        Assert.Equal(2, metrics.OutboundRequests);
        Assert.Equal(2, metrics.MatchedResponses);
        Assert.Equal(1, metrics.MalformedChunks);
        Assert.Equal(1, metrics.NonObjectChunks);
        Assert.Equal(1, metrics.UnknownKeyResponses);
        Assert.Equal(2, metrics.LateOrDuplicateResponses);
    }

    [Fact]
    public void Times_out_pending_requests_once_and_counts_their_late_responses_as_duplicate_or_late()
    {
        var clock = new ManualClock();
        var core = new GameWsConnectionCore(TimeSpan.FromMilliseconds(1000), clock);
        var opened = core.OpenConnection();
        var request = core.CreateRequest("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null);

        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Empty(core.ExpireTimedOutRequests());
        Assert.True(core.IsConnected);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        var expired = core.ExpireTimedOutRequests();
        Assert.Single(expired);
        Assert.Equal(request, expired[0]);
        Assert.Empty(core.ExpireTimedOutRequests());
        Assert.Equal(1, core.Metrics.TimedOutRequests);

        var late = core.ReceiveText(opened.ConnectionId, Response(1, 10));
        Assert.Empty(late.Responses);
        Assert.Equal(1, late.LateOrDuplicateResponses);

        var next = core.CreateRequest("gs.sign.recvGradeRwd", JsonNode.Parse("""{"gradeIdx":0}"""), null);
        Assert.Equal("2", next.Key);
        Assert.Equal(2, core.Metrics.OutboundRequests);
    }

    [Fact]
    public void Disconnect_returns_pending_as_abandoned_and_late_old_epoch_responses_cannot_complete_new_epoch_requests()
    {
        var clock = new ManualClock();
        var core = new GameWsConnectionCore(requestTimeout: null, clock);
        var firstEpoch = core.OpenConnection();
        var first = core.CreateRequest("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null);
        var second = core.CreateRequest("gs.sign.recvGradeRwd", JsonNode.Parse("""{"gradeIdx":0}"""), null);

        var abandoned = core.Disconnect(firstEpoch.ConnectionId);

        Assert.Equal(["1", "2"], abandoned.Select(request => request.Key));
        Assert.False(core.IsConnected);
        Assert.Null(core.ConnectionId);
        Assert.Equal(2, core.Metrics.AbandonedRequests);
        Assert.Empty(core.Disconnect(firstEpoch.ConnectionId));

        var stale = core.ReceiveText(firstEpoch.ConnectionId, Response(1, 10));
        Assert.Empty(stale.Responses);
        Assert.Equal(1, stale.LateConnectionFrames);
        Assert.Equal(2, core.Metrics.AbandonedRequests);

        Assert.Throws<InvalidOperationException>(() =>
            core.CreateRequest("gs.test.ping", new JsonObject(), null));
        Assert.Equal(1, core.Metrics.RejectedWhenClosed);

        var secondEpoch = core.OpenConnection();
        Assert.Equal(2, secondEpoch.ConnectionId);
        Assert.Empty(secondEpoch.Abandoned);
        var fresh = core.CreateRequest("gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null);
        Assert.Equal("1", fresh.Key);
        Assert.Equal(2, fresh.ConnectionId);

        var wrongEpoch = core.ReceiveText(firstEpoch.ConnectionId, Response(1, 10));
        Assert.Empty(wrongEpoch.Responses);
        Assert.Equal(1, wrongEpoch.LateConnectionFrames);
        Assert.Equal(3, core.Metrics.OutboundRequests);

        var rightEpoch = core.ReceiveText(secondEpoch.ConnectionId, Response(1, 10));
        var completed = Assert.Single(rightEpoch.Responses);
        Assert.Equal(fresh, completed.Request);
        Assert.Equal(1, core.Metrics.MatchedResponses);
        Assert.Equal(3, core.Metrics.OutboundRequests);
    }

    [Fact]
    public void Opening_a_connection_abandons_previous_pending_work_and_timeout_must_be_at_least_one_second()
    {
        var clock = new ManualClock();
        var core = new GameWsConnectionCore(TimeSpan.FromSeconds(10), clock);
        var firstEpoch = core.OpenConnection();
        var pending = core.CreateRequest("gs.test.ping", new JsonObject(), null);

        var reopened = core.OpenConnection();

        Assert.Equal(2, reopened.ConnectionId);
        Assert.Equal(pending, Assert.Single(reopened.Abandoned));
        Assert.Equal(1, core.Metrics.AbandonedRequests);
        Assert.Empty(core.Disconnect(firstEpoch.ConnectionId));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameWsConnectionCore(TimeSpan.FromMilliseconds(999), clock));
    }
}
