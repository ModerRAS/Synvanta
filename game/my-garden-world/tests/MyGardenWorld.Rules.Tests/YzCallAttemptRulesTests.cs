using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class YzCallAttemptRulesTests
{
    private static readonly DateOnly Period = new(2026, 12, 28);

    [Fact]
    public void Reserve_then_mark_attempted_and_lookup_reports_attempted()
    {
        var reserved = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(5801, Period));
        Assert.True(reserved.Accepted);
        Assert.Equal(YzCallAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        Assert.Equal(YzCallAttemptState.Attempted, YzCallAttemptRules.Lookup(reserved.State, 5801, Period)); // reservation already blocks re-planning
        var attempted = YzCallAttemptRules.MarkAttempted(reserved.State, 1);
        Assert.True(attempted.Accepted);
        Assert.Equal(YzCallAttemptState.Attempted, YzCallAttemptRules.Lookup(attempted.State, 5801, Period));
    }

    [Fact]
    public void Duplicate_key_or_id_is_rejected()
    {
        var reserved = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(5801, Period));
        Assert.False(YzCallAttemptRules.Reserve(reserved.State, 2, new YzCallAttemptKey(5801, Period)).Accepted);
        Assert.False(YzCallAttemptRules.Reserve(reserved.State, 1, new YzCallAttemptKey(999, Period)).Accepted);
        Assert.False(YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 0, new YzCallAttemptKey(5801, Period)).Accepted);
        Assert.False(YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(0, Period)).Accepted);
    }

    [Fact]
    public void Mark_attempted_requires_reserved_entry()
    {
        Assert.False(YzCallAttemptRules.MarkAttempted(YzCallAttemptLedger.Empty, 1).Accepted);
        var reserved = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(5801, Period));
        Assert.True(YzCallAttemptRules.MarkAttempted(reserved.State, 1).Accepted);
        Assert.False(YzCallAttemptRules.MarkAttempted(YzCallAttemptRules.MarkAttempted(reserved.State, 1).State, 1).Accepted);
    }

    [Fact]
    public void Lookup_is_unknown_for_invalid_state_and_not_attempted_for_other_periods()
    {
        Assert.Equal(YzCallAttemptState.Unknown, YzCallAttemptRules.Lookup(null, 5801, Period));
        Assert.Equal(YzCallAttemptState.Unknown, YzCallAttemptRules.Lookup(YzCallAttemptLedger.Empty, 0, Period));
        Assert.Equal(YzCallAttemptState.NotAttempted, YzCallAttemptRules.Lookup(YzCallAttemptLedger.Empty, 5801, Period));
        var reserved = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(5801, Period));
        Assert.Equal(YzCallAttemptState.NotAttempted, YzCallAttemptRules.Lookup(reserved.State, 5801, Period.AddDays(1)));
    }

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        var reserved = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(5801, Period));
        var json = YzCallAttemptCodec.Serialize(reserved.State);
        Assert.True(YzCallAttemptCodec.TryDeserialize(json, out var back, out _));
        Assert.Equal(reserved.State, back);
        Assert.False(YzCallAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out _));
        Assert.False(YzCallAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out _));
        Assert.False(YzCallAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":5801,\"period\":\"2026-13-01\",\"phase\":0}]}", out _, out _));
        Assert.False(YzCallAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":5801,\"period\":\"2026-12-28\",\"phase\":9}]}", out _, out _));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 5, new YzCallAttemptKey(5801, Period));
        Assert.True(first.Accepted);
        var smaller = YzCallAttemptRules.Reserve(first.State, 2, new YzCallAttemptKey(5802, Period));
        Assert.False(smaller.Accepted); Assert.Equal("yzcall-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(YzCallAttemptRules.Reserve(first.State, 6, new YzCallAttemptKey(5802, Period)).Accepted);
    }
}
