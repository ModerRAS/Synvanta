using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterAttemptRulesTests
{
    private static FreeWaterAttemptLedger Ledger(params FreeWaterAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", 0, 1000);
        Assert.True(reserved.Accepted);
        var pending = FreeWaterAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FreeWaterAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FreeWaterAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_slot_day_rejected_but_other_slot_allowed()
    {
        var first = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", 0, 1000);
        Assert.Equal("free-water-attempt-slot-day-already-attempted", FreeWaterAttemptRules.Reserve(first.State, 2, "2026-12-28", 0, 1001).Reason);
        Assert.True(FreeWaterAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1001).Accepted);
        Assert.True(FreeWaterAttemptRules.Reserve(first.State, 3, "2026-12-29", 0, 1001).Accepted);
    }

    [Fact]
    public void phase_order_and_rejection_category_enforced()
    {
        var reserved = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.Equal("free-water-attempt-not-pending", FreeWaterAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        Assert.Equal("free-water-attempt-not-pending", FreeWaterAttemptRules.MarkRejected(reserved.State, 1, FreeWaterRejectionCategory.ServerRejected).Reason);
        var pending = FreeWaterAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FreeWaterAttemptRules.MarkRejected(pending.State, 1, FreeWaterRejectionCategory.AlreadyReceived);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FreeWaterRejectionCategory.AlreadyReceived, rejected.State!.Entries[0].Rejection);
        Assert.Equal("free-water-attempt-not-pending", FreeWaterAttemptRules.MarkConfirmed(rejected.State, 1).Reason);
    }

    [Fact]
    public void negative_slot_and_duplicate_attempt_id_rejected()
    {
        Assert.Equal("free-water-attempt-invalid-input", FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", -1, 1000).Reason);
        var first = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", 0, 1000);
        Assert.Equal("free-water-attempt-duplicate-attempt-id", FreeWaterAttemptRules.Reserve(first.State, 1, "2026-12-28", 1, 1000).Reason);
    }

    [Fact]
    public void attempted_slot_indices_for_day_sorted_and_deduped()
    {
        var first = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        var second = FreeWaterAttemptRules.Reserve(first.State, 2, "2026-12-28", 0, 1000);
        var attempted = FreeWaterAttemptRules.AttemptedSlotIndicesForDay(second.State, "2026-12-28");
        Assert.Equal(new long[] { 0, 1 }, attempted.ToArray());
        Assert.Empty(FreeWaterAttemptRules.AttemptedSlotIndicesForDay(second.State, "2026-12-29"));
    }

    [Fact]
    public void full_ledger_fails_closed()
    {
        var entries = new List<FreeWaterAttemptEntry>();
        for (var i = 0; i < FreeWaterAttemptRules.MaxKeptAttempts; i++)
            entries.Add(new FreeWaterAttemptEntry(i + 1, "2026-12-28", i, 1000, FreeWaterAttemptPhase.Reserved, -1));
        var full = Ledger(entries.ToArray());
        Assert.True(FreeWaterAttemptRules.IsValid(full));
        Assert.Equal("free-water-attempt-ledger-full", FreeWaterAttemptRules.Reserve(full, FreeWaterAttemptRules.MaxKeptAttempts + 1, "2026-12-29", 0, 1000).Reason);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 5, "2026-12-28", 0, 1000);
        Assert.True(first.Accepted);
        var smaller = FreeWaterAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("free-water-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(FreeWaterAttemptRules.Reserve(first.State, 6, "2026-12-28", 1, 1001).Accepted);
    }
}
