using System.Text.Json;
using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class MonthFlowerAttemptCodecTests
{
    [Fact]
    public void Round_trip_covers_empty_pending_inflight_confirmed_rejected_and_delivery_unknown()
    {
        var p = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 41).State;
        var f = MonthFlowerAttemptRules.MarkInFlight(p).State;
        var states = new[] { MonthFlowerAttemptRules.Empty, p, f, MonthFlowerAttemptRules.Settle(f, MonthFlowerAttemptOutcome.Confirmed).State,
            MonthFlowerAttemptRules.Settle(f, MonthFlowerAttemptOutcome.BusinessRejected).State, MonthFlowerAttemptRules.Settle(f, MonthFlowerAttemptOutcome.Unknown).State };
        foreach (var state in states)
        {
            var json = MonthFlowerAttemptCodec.Serialize(state); Assert.True(MonthFlowerAttemptCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read);
            using var doc = JsonDocument.Parse(json); Assert.Equal(5, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        }
        Assert.Equal("{\"version\":1,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}", MonthFlowerAttemptCodec.Serialize(MonthFlowerAttemptRules.Empty));
        Assert.Equal("{\"version\":1,\"attemptsThisCycle\":1,\"confirmedFlowerId\":null,\"pendingFlowerId\":41,\"pendingPhase\":2}", MonthFlowerAttemptCodec.Serialize(f));
    }

    [Fact]
    public void Empty_malformed_duplicate_unknown_missing_or_mistyped_json_is_rejected()
    {
        foreach (var text in new string?[] { null, "", "  \n" }) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("month-flower-attempt-json-empty", e); Assert.Null(s); }
        foreach (var text in new[] { "{", "{\"version\":1} trailing" }) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("month-flower-attempt-json-invalid", e); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"" }) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("month-flower-attempt-schema-invalid", e); }
        var valid = "{\"version\":1,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}";
        var bads = new[] { "{}", "[]", "{\"version\":1}", "{\"version\":1,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0,\"extra\":0}",
            "{\"version\":1,\"version\":1,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}",
            valid.Replace("\"attemptsThisCycle\":0", "\"attemptsThisCycle\":\"0\""), valid.Replace("\"attemptsThisCycle\":0", "\"attemptsThisCycle\":0.5"), valid.Replace("\"pendingPhase\":0", "\"pendingPhase\":\"0\""),
            valid.Replace("\"confirmedFlowerId\":null", "\"confirmedFlowerId\":1.0") };
        foreach (var text in bads) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("month-flower-attempt-schema-invalid", e); Assert.Null(s); }
    }

    [Fact]
    public void Unsupported_version_and_semantically_invalid_state_or_unserializable_state_never_round_trip()
    {
        var valid = "{\"version\":1,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}";
        foreach (var version in new[] { "0", "2", "-1", "2147483648" })
        { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(valid.Replace("\"version\":1", "\"version\":" + version), out _, out var e)); Assert.Equal(version == "2147483648" ? "month-flower-attempt-json-invalid" : "month-flower-attempt-version-unsupported", e); }
        var badStates = new[] { valid.Replace("\"attemptsThisCycle\":0", "\"attemptsThisCycle\":-1"), valid.Replace("\"confirmedFlowerId\":null", "\"confirmedFlowerId\":0"),
            valid.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":3"), valid.Replace("\"pendingPhase\":0", "\"pendingPhase\":1"), valid.Replace("\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0", "\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":5,\"pendingPhase\":1") };
        foreach (var text in badStates.Concat(new[] { valid.Replace("\"confirmedFlowerId\":null", "\"confirmedFlowerId\":0"), valid.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":0") })) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("month-flower-attempt-state-invalid", e); }
        foreach (var phase in new[] { "4", "-1" }) { Assert.False(MonthFlowerAttemptCodec.TryDeserialize(valid.Replace("\"pendingPhase\":0", "\"pendingPhase\":" + phase), out _, out var e)); Assert.Equal("month-flower-attempt-schema-invalid", e); }
        Assert.Throws<ArgumentException>(() => MonthFlowerAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => MonthFlowerAttemptCodec.Serialize(new(-1, null, null, MonthFlowerPendingPhase.None)));
    }
}
