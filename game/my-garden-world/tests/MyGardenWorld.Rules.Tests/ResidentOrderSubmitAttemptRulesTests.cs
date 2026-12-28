using System.Collections.Immutable;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderSubmitAttemptRulesTests
{
    private static ResidentOrderSubmitAttemptLedger Ledger(params ResidentOrderSubmitAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 3, "ord-9", 1000);
        Assert.True(reserved.Accepted);
        var pending = ResidentOrderSubmitAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = ResidentOrderSubmitAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(ResidentOrderSubmitAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_order_instance_rejected_but_refill_order_allowed()
    {
        var first = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 3, "ord-9", 1000);
        Assert.Equal("resident-order-submit-attempt-order-day-already-attempted", ResidentOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 3, "ord-9", 1001).Reason);
        Assert.True(ResidentOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 3, "ord-10", 1001).Accepted);
        Assert.Equal("resident-order-submit-attempt-input-invalid", ResidentOrderSubmitAttemptRules.Reserve(first.State, 3, "2026-12-28", 0, "ord-11", 1001).Reason);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 5, "2026-12-28", 3, "ord-9", 1000);
        Assert.True(first.Accepted);
        var smaller = ResidentOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 3, "ord-10", 1001);
        Assert.False(smaller.Accepted);
        Assert.Equal("resident-order-submit-attempt-id-not-increasing", smaller.Reason);
        Assert.True(ResidentOrderSubmitAttemptRules.IsValid(smaller.State));
        Assert.True(first.State.Equals(smaller.State));
        var next = ResidentOrderSubmitAttemptRules.Reserve(first.State, 6, "2026-12-28", 3, "ord-10", 1001);
        Assert.True(next.Accepted);
        Assert.True(ResidentOrderSubmitAttemptRules.IsValid(next.State));
        Assert.Equal(new long[] { 5, 6 }, next.State.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 3, "ord-9", 1000);
        Assert.Equal("resident-order-submit-attempt-not-pending", ResidentOrderSubmitAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = ResidentOrderSubmitAttemptRules.MarkPending(reserved.State, 1);
        var rejected = ResidentOrderSubmitAttemptRules.MarkRejected(pending.State, 1, ResidentOrderSubmitRejectionCategory.InsufficientStock);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)ResidentOrderSubmitRejectionCategory.InsufficientStock, rejected.State.Entries[0].Rejection);
        Assert.False(ResidentOrderSubmitAttemptRules.IsValid(Ledger(new ResidentOrderSubmitAttemptEntry(1, "2026-12-28", 3, "ord-9", 1000, ResidentOrderSubmitAttemptPhase.Reserved, 0))));
        Assert.False(ResidentOrderSubmitAttemptRules.IsValid(Ledger(new ResidentOrderSubmitAttemptEntry(1, "2026-12-28", 3, " ", 1000, ResidentOrderSubmitAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_order_ids_for_box_day_are_sorted_distinct()
    {
        var first = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 3, "ord-9", 1000);
        var second = ResidentOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 3, "ord-7", 1000);
        var attempted = ResidentOrderSubmitAttemptRules.AttemptedOrderIdsForBoxDay(second.State, "2026-12-28", 3);
        Assert.Equal(2, attempted.Count); Assert.Equal("ord-7", attempted[0]); Assert.Equal("ord-9", attempted[1]);
        Assert.Empty(ResidentOrderSubmitAttemptRules.AttemptedOrderIdsForBoxDay(second.State, "2026-12-28", 4));
    }
}