using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackMakeAttemptRulesTests
{
    private static FlowerRackMakeAttemptLedger Ledger(params FlowerRackMakeAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackMakeAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackMakeAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackMakeAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_art_day_rejected()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.Equal("flower-rack-make-attempt-art-day-already-attempted", FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 42, 1001).Reason);
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 43, 1001).Accepted);
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 3, "2026-12-29", 42, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.Equal("flower-rack-make-attempt-not-pending", FlowerRackMakeAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackMakeAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackMakeAttemptRules.MarkRejected(pending.State, 1, FlowerRackMakeRejectionCategory.OrderPressure);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackMakeRejectionCategory.OrderPressure, rejected.State.Entries[0].Rejection);
        Assert.False(FlowerRackMakeAttemptRules.IsValid(Ledger(new FlowerRackMakeAttemptEntry(1, "2026-12-28", 42, 1000, FlowerRackMakeAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(Ledger(new FlowerRackMakeAttemptEntry(1, "2026-12-28", 0, 1000, FlowerRackMakeAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_art_ids_for_day_are_sorted_distinct()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 43, 1000);
        var second = FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 41, 1000);
        var attempted = FlowerRackMakeAttemptRules.AttemptedArtIdsForDay(second.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal(41L, attempted[0]); Assert.Equal(43L, attempted[1]);
        Assert.Empty(FlowerRackMakeAttemptRules.AttemptedArtIdsForDay(second.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 5, "2026-12-28", 42, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 43, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-make-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 6, "2026-12-28", 43, 1001).Accepted);
    }

    [Fact]
    public void is_valid_rejects_over_capacity_and_duplicate_day_art_key()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<FlowerRackMakeAttemptEntry>();
        for (var i = 1; i <= FlowerRackMakeAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(new FlowerRackMakeAttemptEntry(i, "day-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), i, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(new FlowerRackMakeAttemptLedger(builder.ToImmutable())));
        var duplicate = new FlowerRackMakeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new FlowerRackMakeAttemptEntry(1, "2026-12-28", 42, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection),
            new FlowerRackMakeAttemptEntry(2, "2026-12-28", 42, 1001, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection)));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(duplicate));
    }
}
