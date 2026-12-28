using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackSellAttemptRulesTests
{
    private static FlowerRackSellAttemptLedger Ledger(params FlowerRackSellAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackSellAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackSellAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackSellAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_collect_day_rejected()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.Equal("flower-rack-sell-attempt-sell-day-already-attempted", FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-1", 3, 1001).Reason);
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-2", 1, 1001).Accepted);
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 3, "2026-12-29", "sell-batch-1", 3, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.Equal("flower-rack-sell-attempt-not-pending", FlowerRackSellAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackSellAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackSellAttemptRules.MarkRejected(pending.State, 1, FlowerRackSellRejectionCategory.NoMatureItem);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackSellRejectionCategory.NoMatureItem, rejected.State.Entries[0].Rejection);
        Assert.False(FlowerRackSellAttemptRules.IsValid(Ledger(new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackSellAttemptRules.IsValid(Ledger(new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 0, 1000, FlowerRackSellAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_collect_keys_for_day()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "batch-b", 2, 1000);
        var second = FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "batch-a", 1, 1000);
        var locked = FlowerRackSellAttemptRules.MarkLockedUnknown(FlowerRackSellAttemptRules.MarkPending(second.State, 2).State, 2);
        Assert.True(locked.Accepted);
        var attempted = FlowerRackSellAttemptRules.AttemptedSellKeysForDay(locked.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal("batch-a", attempted[0]); Assert.Equal("batch-b", attempted[1]);
        var lockedKeys = FlowerRackSellAttemptRules.LockedSellKeysForDay(locked.State, "2026-12-28");
        Assert.Single(lockedKeys); Assert.Equal("batch-a", lockedKeys[0]);
        Assert.Empty(FlowerRackSellAttemptRules.AttemptedSellKeysForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 5, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-2", 3, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-sell-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 6, "2026-12-28", "sell-batch-2", 3, 1001).Accepted);
    }
}
