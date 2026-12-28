using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandActionAttemptRulesTests
{
    private static GardenLandActionAttemptLedger Ledger(params GardenLandActionAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000);
        Assert.True(reserved.Accepted);
        var pending = GardenLandActionAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandActionAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(GardenLandActionAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void flower_id_rules_per_action_and_duplicate_land_action_day()
    {
        Assert.Equal("garden-land-action-attempt-input-invalid", GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 5, 42, 1000).Reason);
        Assert.Equal("garden-land-action-attempt-input-invalid", GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 0, 1000).Reason);
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1000);
        Assert.Equal("garden-land-action-attempt-land-action-day-already-attempted", GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1001).Reason);
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.SpeedUpFree, 5, 0, 1001).Accepted);
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 3, "2026-12-29", GardenLandActionKind.Water, 5, 0, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.SpeedUpFree, 3, 0, 1000);
        Assert.Equal("garden-land-action-attempt-not-pending", GardenLandActionAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = GardenLandActionAttemptRules.MarkPending(reserved.State, 1);
        var rejected = GardenLandActionAttemptRules.MarkRejected(pending.State, 1, GardenLandActionRejectionCategory.ThresholdNotMet);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)GardenLandActionRejectionCategory.ThresholdNotMet, rejected.State.Entries[0].Rejection);
        Assert.False(GardenLandActionAttemptRules.IsValid(Ledger(new GardenLandActionAttemptEntry(1, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, GardenLandActionAttemptPhase.Reserved, 0))));
        Assert.False(GardenLandActionAttemptRules.IsValid(Ledger(new GardenLandActionAttemptEntry(1, "2026-12-28", (GardenLandActionKind)9, 5, 0, 1000, GardenLandActionAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_land_ids_for_day_are_sorted_distinct()
    {
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 7, 0, 1000);
        var second = GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Water, 3, 0, 1000);
        var attempted = GardenLandActionAttemptRules.AttemptedLandIdsForDay(second.State, "2026-12-28", GardenLandActionKind.Water);
        Assert.Equal(2, attempted.Count); Assert.Equal(3L, attempted[0]); Assert.Equal(7L, attempted[1]);
        Assert.Empty(GardenLandActionAttemptRules.AttemptedLandIdsForDay(second.State, "2026-12-28", GardenLandActionKind.Plant));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 5, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000);
        Assert.True(first.Accepted);
        var smaller = GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Plant, 6, 42, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("garden-land-action-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 6, "2026-12-28", GardenLandActionKind.Plant, 6, 42, 1001).Accepted);
    }
}
