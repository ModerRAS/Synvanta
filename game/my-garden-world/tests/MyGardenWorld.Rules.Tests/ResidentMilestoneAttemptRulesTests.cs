using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentMilestoneAttemptRulesTests
{
    [Fact]
    public void reserve_pending_confirm_flow()
    {
        var r = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "2026-12-28", 1, 100);
        Assert.True(r.Accepted);
        var p = ResidentMilestoneAttemptRules.MarkPending(r.State, 1);
        Assert.True(p.Accepted);
        var c = ResidentMilestoneAttemptRules.MarkConfirmed(p.State, 1);
        Assert.True(c.Accepted);
        Assert.Single(ResidentMilestoneAttemptRules.ConfirmedTargets(c.State, "2026-12-28"), t => t == 1);
    }

    [Fact]
    public void second_attempt_for_same_tier_blocked_and_rejected_does_not_block()
    {
        var r = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "2026-12-01", 2, 100);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(r.State, 2, "2026-12-01", 2, 200).Accepted);
        var p = ResidentMilestoneAttemptRules.MarkPending(r.State, 1);
        var rej = ResidentMilestoneAttemptRules.MarkRejected(p.State, 1, ResidentMilestoneRejectionCategory.Unknown);
        Assert.True(rej.Accepted);
        Assert.True(ResidentMilestoneAttemptRules.Reserve(rej.State, 2, "2026-12-01", 2, 300).Accepted);
    }

    [Fact]
    public void cycle_limit_four_non_rejected()
    {
        var state = ResidentMilestoneAttemptLedger.Empty;
        for (var target = 1; target <= 4; target++)
        {
            var r = ResidentMilestoneAttemptRules.Reserve(state, target, "2026-12-01", target, 100 * target);
            Assert.True(r.Accepted); state = r.State;
        }
        Assert.Equal(4, ResidentMilestoneAttemptRules.CycleAttemptCount(state, "2026-12-01"));
        Assert.False(ResidentMilestoneAttemptRules.Reserve(state, 9, "2026-12-01", 1, 900).Accepted);
    }

    [Fact]
    public void invalid_inputs_rejected()
    {
        Assert.False(ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 0, "2026-12-01", 1, 100).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "2026-12-01", 5, 100).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, " ", 1, 100).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(null, 1, "2026-12-01", 1, 100).Accepted);
    }

    [Fact]
    public void phase_transitions_require_pending()
    {
        var r = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "2026-12-01", 1, 100);
        Assert.False(ResidentMilestoneAttemptRules.MarkConfirmed(r.State, 1).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.MarkRejected(r.State, 1, ResidentMilestoneRejectionCategory.Unknown).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.MarkPending(r.State, 99).Accepted);
    }

    [Fact]
    public void invalid_state_and_rejection_category()
    {
        var bad = new ResidentMilestoneAttemptLedger(new System.Collections.Immutable.ImmutableArray<ResidentMilestoneAttemptEntry>());
        Assert.False(ResidentMilestoneAttemptRules.Reserve(bad, 1, "2026-12-01", 1, 100).Accepted);
        var r = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, "2026-12-01", 1, 100);
        var p = ResidentMilestoneAttemptRules.MarkPending(r.State, 1);
        Assert.False(ResidentMilestoneAttemptRules.MarkRejected(p.State, 1, (ResidentMilestoneRejectionCategory)9).Accepted);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 5, "2026-12-28", 1, 100);
        Assert.True(first.Accepted);
        var smaller = ResidentMilestoneAttemptRules.Reserve(first.State, 2, "2026-12-28", 2, 101);
        Assert.False(smaller.Accepted); Assert.Equal("resident-milestone-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(ResidentMilestoneAttemptRules.Reserve(first.State, 6, "2026-12-28", 2, 101).Accepted);
    }
}
