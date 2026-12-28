using System.Collections.Immutable;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentMilestoneAttemptRulesTests
{
    [Fact]
    public void reserve_pending_confirm_progression()
    {
        var reserved = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, 2);
        Assert.True(reserved.Accepted);
        Assert.Equal(ResidentMilestoneAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        var pending = ResidentMilestoneAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        Assert.Equal(ResidentMilestoneAttemptPhase.Pending, pending.State.Entries[0].Phase);
        var confirmed = ResidentMilestoneAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(ResidentMilestoneAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void phase_skips_and_duplicates_rejected()
    {
        var reserved = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, 1).State;
        Assert.False(ResidentMilestoneAttemptRules.MarkConfirmed(reserved, 1).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(reserved, 2, 1).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(reserved, 1, 2).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.MarkPending(reserved, 99).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(reserved, 3, 0).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(reserved, 3, 5).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(reserved, 0, 3).Accepted);
    }

    [Fact]
    public void codec_round_trip_and_strict_rejections()
    {
        var ledger = new ResidentMilestoneAttemptLedger(ImmutableArray.Create(new ResidentMilestoneAttemptEntry(7, 3, ResidentMilestoneAttemptPhase.Pending)));
        var json = ResidentMilestoneAttemptCodec.Serialize(ledger);
        Assert.True(ResidentMilestoneAttemptCodec.TryDeserialize(json, out var back, out var error));
        Assert.Null(error); Assert.True(back!.Equals(ledger));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"target\":9,\"phase\":0}]}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"target\":1,\"phase\":9}]}", out _, out _));
        Assert.False(ResidentMilestoneAttemptCodec.TryDeserialize("not json", out _, out _));
    }
}