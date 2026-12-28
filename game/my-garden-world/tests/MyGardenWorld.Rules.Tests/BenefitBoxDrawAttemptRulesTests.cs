using System.Collections.Immutable;
using MyGardenWorld.Rules.BenefitBox;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class BenefitBoxDrawAttemptRulesTests
{
    private static BenefitBoxDrawAttemptLedger Ledger(params BenefitBoxDrawAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.True(reserved.Accepted);
        var pending = BenefitBoxDrawAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = BenefitBoxDrawAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(BenefitBoxDrawAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_draw_day_rejected_but_other_draw_allowed()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.Equal("benefit-box-draw-attempt-draw-day-already-attempted", BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1001).Reason);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 2, 1001).Accepted);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 3, "2026-12-29", 1, 1001).Accepted);
    }

    [Fact]
    public void phase_order_and_rejection_category_enforced()
    {
        var reserved = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkRejected(reserved.State, 1, BenefitBoxDrawRejectionCategory.ServerRejected).Reason);
        var pending = BenefitBoxDrawAttemptRules.MarkPending(reserved.State, 1);
        var rejected = BenefitBoxDrawAttemptRules.MarkRejected(pending.State, 1, BenefitBoxDrawRejectionCategory.ExperienceGuard);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)BenefitBoxDrawRejectionCategory.ExperienceGuard, rejected.State!.Entries[0].Rejection);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkConfirmed(rejected.State, 1).Reason);
    }

    [Fact]
    public void attempted_draw_nos_for_day_sorted_and_deduped()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 3, 1000);
        var second = BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1000);
        var attempted = BenefitBoxDrawAttemptRules.AttemptedDrawNosForDay(second.State, "2026-12-28");
        Assert.Equal(new long[] { 1, 3 }, attempted.ToArray());
        Assert.Empty(BenefitBoxDrawAttemptRules.AttemptedDrawNosForDay(second.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 5, "2026-12-28", 1, 1000);
        Assert.True(first.Accepted);
        var smaller = BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 2, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("benefit-box-draw-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 6, "2026-12-28", 2, 1001).Accepted);
    }
}
