using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackGoldCollectAttemptRulesTests
{
    private static FlowerRackGoldCollectAttemptLedger Ledger(params FlowerRackGoldCollectAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackGoldCollectAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackGoldCollectAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackGoldCollectAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_collect_day_rejected()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.Equal("flower-rack-gold-collect-attempt-collect-day-already-attempted", FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-1", 3, 1001).Reason);
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-2", 1, 1001).Accepted);
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 3, "2026-12-29", "rack-batch-1", 3, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.Equal("flower-rack-gold-collect-attempt-not-pending", FlowerRackGoldCollectAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackGoldCollectAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackGoldCollectAttemptRules.MarkRejected(pending.State, 1, FlowerRackGoldCollectRejectionCategory.NoMatureGold);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackGoldCollectRejectionCategory.NoMatureGold, rejected.State.Entries[0].Rejection);
        Assert.False(FlowerRackGoldCollectAttemptRules.IsValid(Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-28", "rack-batch-1", 3, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackGoldCollectAttemptRules.IsValid(Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-28", "rack-batch-1", 0, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_collect_keys_for_day()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "batch-b", 2, 1000);
        var second = FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "batch-a", 1, 1000);
        var locked = FlowerRackGoldCollectAttemptRules.MarkLockedUnknown(FlowerRackGoldCollectAttemptRules.MarkPending(second.State, 2).State, 2);
        Assert.True(locked.Accepted);
        var attempted = FlowerRackGoldCollectAttemptRules.AttemptedCollectKeysForDay(locked.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal("batch-a", attempted[0]); Assert.Equal("batch-b", attempted[1]);
        var lockedKeys = FlowerRackGoldCollectAttemptRules.LockedCollectKeysForDay(locked.State, "2026-12-28");
        Assert.Single(lockedKeys); Assert.Equal("batch-a", lockedKeys[0]);
        Assert.Empty(FlowerRackGoldCollectAttemptRules.AttemptedCollectKeysForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 5, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-2", 3, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-gold-collect-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 6, "2026-12-28", "rack-batch-2", 3, 1001).Accepted);
    }
}
