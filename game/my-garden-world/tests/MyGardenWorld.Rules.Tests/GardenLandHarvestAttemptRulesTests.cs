using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandHarvestAttemptRulesTests
{
    private static GardenLandHarvestAttemptLedger Ledger(params GardenLandHarvestAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.True(reserved.Accepted);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandHarvestAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(GardenLandHarvestAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_land_day_and_duplicate_id_rejected()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.Equal("garden-land-harvest-attempt-id-already-recorded", GardenLandHarvestAttemptRules.Reserve(first.State, 1, "2026-12-28", 1002, 1001).Reason);
        Assert.Equal("garden-land-harvest-attempt-land-day-already-attempted", GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1001, 1001).Reason);
        Assert.True(GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-29", 1001, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.Equal("garden-land-harvest-attempt-not-pending", GardenLandHarvestAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        Assert.Equal("garden-land-harvest-attempt-not-pending", GardenLandHarvestAttemptRules.MarkRejected(reserved.State, 1, GardenLandHarvestRejectionCategory.ServerRejected).Reason);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        Assert.Equal("garden-land-harvest-attempt-not-reserved", GardenLandHarvestAttemptRules.MarkPending(pending.State, 1).Reason);
    }

    [Fact]
    public void rejection_categories_and_invalid_states()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        var rejected = GardenLandHarvestAttemptRules.MarkRejected(pending.State, 1, GardenLandHarvestRejectionCategory.GuardBlocked);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)GardenLandHarvestRejectionCategory.GuardBlocked, rejected.State.Entries[0].Rejection);
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 1001, 1000, GardenLandHarvestAttemptPhase.Reserved, 0))));
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 0, 1000, GardenLandHarvestAttemptPhase.Reserved, -1))));
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 1001, -1, GardenLandHarvestAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_land_ids_for_day()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1002, 1000);
        var second = GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1001, 1001);
        var pending = GardenLandHarvestAttemptRules.MarkPending(second.State, 2);
        var locked = GardenLandHarvestAttemptRules.MarkLockedUnknown(pending.State, 2);
        Assert.Equal(new long[] { 1001, 1002 }, GardenLandHarvestAttemptRules.AttemptedLandIdsForDay(locked.State, "2026-12-28"));
        Assert.Equal(new long[] { 1001 }, GardenLandHarvestAttemptRules.LockedLandIdsForDay(locked.State, "2026-12-28"));
        Assert.Empty(GardenLandHarvestAttemptRules.AttemptedLandIdsForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 5, "2026-12-28", 1001, 1000);
        Assert.True(first.Accepted);
        var smaller = GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1002, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("garden-land-harvest-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(GardenLandHarvestAttemptRules.Reserve(first.State, 6, "2026-12-28", 1002, 1001).Accepted);
    }
}
