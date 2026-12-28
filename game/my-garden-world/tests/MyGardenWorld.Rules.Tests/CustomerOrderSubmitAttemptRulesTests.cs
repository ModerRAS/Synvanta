using System.Collections.Immutable;
using MyGardenWorld.Rules.CustomerOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderSubmitAttemptRulesTests
{
    private static CustomerOrderSubmitAttemptLedger Ledger(params CustomerOrderSubmitAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 7, "fp-9", 1000);
        Assert.True(reserved.Accepted);
        var pending = CustomerOrderSubmitAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = CustomerOrderSubmitAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(CustomerOrderSubmitAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_npc_day_fingerprint_rejected_but_other_fingerprint_allowed()
    {
        var first = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 7, "fp-9", 1000);
        Assert.Equal("customer-order-submit-attempt-npc-day-already-attempted", CustomerOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 7, "fp-9", 1001).Reason);
        Assert.True(CustomerOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 7, "fp-10", 1001).Accepted);
        Assert.Equal("customer-order-submit-attempt-attempt-id-already-exists", CustomerOrderSubmitAttemptRules.Reserve(first.State, 1, "2026-12-28", 8, "fp-11", 1001).Reason);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 7, "fp-9", 1000);
        Assert.Equal("customer-order-submit-attempt-not-pending", CustomerOrderSubmitAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = CustomerOrderSubmitAttemptRules.MarkPending(reserved.State, 1);
        var rejected = CustomerOrderSubmitAttemptRules.MarkRejected(pending.State, 1, CustomerOrderSubmitRejectionCategory.StockInsufficient);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)CustomerOrderSubmitRejectionCategory.StockInsufficient, rejected.State!.Entries[0].Rejection);
        Assert.False(CustomerOrderSubmitAttemptRules.IsValid(Ledger(new CustomerOrderSubmitAttemptEntry(1, "2026-12-28", 7, "fp-9", 1000, CustomerOrderSubmitAttemptPhase.Reserved, 0))));
        Assert.False(CustomerOrderSubmitAttemptRules.IsValid(Ledger(new CustomerOrderSubmitAttemptEntry(1, "2026-12-28", 7, " ", 1000, CustomerOrderSubmitAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_npc_ids_for_day_are_sorted_distinct()
    {
        var first = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, "2026-12-28", 9, "fp-9", 1000);
        var second = CustomerOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 7, "fp-7", 1000);
        var attempted = CustomerOrderSubmitAttemptRules.AttemptedNpcIdsForDay(second.State!, "2026-12-28");
        Assert.Equal(new long[] { 7, 9 }, attempted.ToArray());
        Assert.Empty(CustomerOrderSubmitAttemptRules.AttemptedNpcIdsForDay(second.State!, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 5, "2026-12-28", 7, "fp-9", 1000);
        Assert.True(first.Accepted);
        var smaller = CustomerOrderSubmitAttemptRules.Reserve(first.State, 2, "2026-12-28", 8, "fp-10", 1001);
        Assert.False(smaller.Accepted); Assert.Equal("customer-order-submit-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(CustomerOrderSubmitAttemptRules.Reserve(first.State, 6, "2026-12-28", 8, "fp-10", 1001).Accepted);
    }
}
