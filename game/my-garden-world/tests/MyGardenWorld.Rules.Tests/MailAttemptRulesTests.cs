using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailAttemptRulesTests
{
    [Fact]
    public void Reserve_then_mark_attempted_and_lookup_reports_attempted()
    {
        var reserved = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(42, 0));
        Assert.True(reserved.Accepted);
        Assert.Equal(MailAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        Assert.Equal(MailAttemptState.Attempted, MailAttemptRules.Lookup(reserved.State, 42, 0)); // reservation already blocks re-planning
        var attempted = MailAttemptRules.MarkAttempted(reserved.State, 1);
        Assert.True(attempted.Accepted);
        Assert.Equal(MailAttemptPhase.Attempted, attempted.State.Entries[0].Phase);
        Assert.Equal(MailAttemptState.Attempted, MailAttemptRules.Lookup(attempted.State, 42, 0));
    }

    [Fact]
    public void Reserve_rejects_duplicate_key_or_id_and_invalid_inputs()
    {
        var reserved = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(42, 0));
        Assert.False(MailAttemptRules.Reserve(reserved.State, 2, new MailAttemptKey(42, 0)).Accepted);
        Assert.False(MailAttemptRules.Reserve(reserved.State, 1, new MailAttemptKey(43, 0)).Accepted);
        Assert.False(MailAttemptRules.Reserve(MailAttemptLedger.Empty, 0, new MailAttemptKey(42, 0)).Accepted);
        Assert.False(MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(0, 0)).Accepted);
        Assert.False(MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(-1, 0)).Accepted);
        Assert.False(MailAttemptRules.Reserve(null, 1, new MailAttemptKey(42, 0)).Accepted);
    }

    [Fact]
    public void Mark_attempted_requires_reserved_entry()
    {
        var reserved = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(0, 7));
        Assert.True(reserved.Accepted);
        Assert.False(MailAttemptRules.MarkAttempted(reserved.State, 99).Accepted);
        Assert.True(MailAttemptRules.MarkAttempted(reserved.State, 1).Accepted);
        Assert.False(MailAttemptRules.MarkAttempted(MailAttemptRules.MarkAttempted(reserved.State, 1).State, 1).Accepted);
    }

    [Fact]
    public void Lookup_unknown_for_invalid_state_or_zero_identity_and_not_attempted_when_absent()
    {
        Assert.Equal(MailAttemptState.Unknown, MailAttemptRules.Lookup(null, 42, 0));
        Assert.Equal(MailAttemptState.Unknown, MailAttemptRules.Lookup(MailAttemptLedger.Empty, 0, 0));
        Assert.Equal(MailAttemptState.NotAttempted, MailAttemptRules.Lookup(MailAttemptLedger.Empty, 42, 0));
        var reserved = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(42, 0));
        Assert.Equal(MailAttemptState.NotAttempted, MailAttemptRules.Lookup(reserved.State, 43, 0));
    }

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        var reserved = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(42, 0));
        var json = MailAttemptCodec.Serialize(reserved.State);
        Assert.True(MailAttemptCodec.TryDeserialize(json, out var back, out _));
        Assert.Equal(reserved.State, back);
        Assert.True(MailAttemptCodec.TryDeserialize(MailAttemptCodec.Serialize(MailAttemptLedger.Empty), out var emptyBack, out _));
        Assert.Equal(MailAttemptLedger.Empty, emptyBack);
        Assert.False(MailAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out _));
        Assert.False(MailAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"msId\":42,\"allId\":0,\"phase\":0,\"extra\":1}]}", out _, out _));
        Assert.False(MailAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"msId\":0,\"allId\":0,\"phase\":0}]}", out _, out _));
        Assert.False(MailAttemptCodec.TryDeserialize("not-json", out _, out _));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = MailAttemptRules.Reserve(MailAttemptLedger.Empty, 5, new MailAttemptKey(42, 0));
        Assert.True(first.Accepted);
        var smaller = MailAttemptRules.Reserve(first.State, 2, new MailAttemptKey(43, 0));
        Assert.False(smaller.Accepted); Assert.Equal("mail-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(MailAttemptRules.Reserve(first.State, 6, new MailAttemptKey(43, 0)).Accepted);
    }
}
