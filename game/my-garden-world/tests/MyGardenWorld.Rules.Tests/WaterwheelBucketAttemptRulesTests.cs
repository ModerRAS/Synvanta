using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelBucketAttemptRulesTests
{
    private static WaterwheelBucketAttemptLedger Ledger(params WaterwheelBucketAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = WaterwheelBucketAttemptRules.Reserve(WaterwheelBucketAttemptLedger.Empty, 1, "2026-12-28", 4, 1000);
        Assert.True(reserved.Accepted);
        var pending = WaterwheelBucketAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = WaterwheelBucketAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(WaterwheelBucketAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_bucket_day_rejected_but_other_bucket_allowed()
    {
        var first = WaterwheelBucketAttemptRules.Reserve(WaterwheelBucketAttemptLedger.Empty, 1, "2026-12-28", 4, 1000);
        Assert.Equal("waterwheel-bucket-attempt-bucket-day-already-attempted", WaterwheelBucketAttemptRules.Reserve(first.State, 2, "2026-12-28", 4, 1001).Reason);
        Assert.True(WaterwheelBucketAttemptRules.Reserve(first.State, 2, "2026-12-28", 5, 1001).Accepted);
        Assert.Equal("waterwheel-bucket-attempt-attempt-id-already-exists", WaterwheelBucketAttemptRules.Reserve(first.State, 1, "2026-12-29", 6, 1001).Reason);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = WaterwheelBucketAttemptRules.Reserve(WaterwheelBucketAttemptLedger.Empty, 1, "2026-12-28", 4, 1000);
        Assert.Equal("waterwheel-bucket-attempt-not-pending", WaterwheelBucketAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = WaterwheelBucketAttemptRules.MarkPending(reserved.State, 1);
        var rejected = WaterwheelBucketAttemptRules.MarkRejected(pending.State, 1, WaterwheelBucketRejectionCategory.EvidenceInsufficient);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)WaterwheelBucketRejectionCategory.EvidenceInsufficient, rejected.State!.Entries[0].Rejection);
        Assert.False(WaterwheelBucketAttemptRules.IsValid(Ledger(new WaterwheelBucketAttemptEntry(1, "2026-12-28", 4, 1000, WaterwheelBucketAttemptPhase.Reserved, 0))));
        Assert.False(WaterwheelBucketAttemptRules.IsValid(Ledger(new WaterwheelBucketAttemptEntry(1, "2026-12-28", 0, 1000, WaterwheelBucketAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_bucket_nos_for_day_are_sorted_distinct()
    {
        var first = WaterwheelBucketAttemptRules.Reserve(WaterwheelBucketAttemptLedger.Empty, 1, "2026-12-28", 9, 1000);
        var second = WaterwheelBucketAttemptRules.Reserve(first.State, 2, "2026-12-28", 4, 1000);
        var attempted = WaterwheelBucketAttemptRules.AttemptedBucketNosForDay(second.State!, "2026-12-28");
        Assert.Equal(new long[] { 4, 9 }, attempted.ToArray());
        Assert.Empty(WaterwheelBucketAttemptRules.AttemptedBucketNosForDay(second.State!, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = WaterwheelBucketAttemptRules.Reserve(WaterwheelBucketAttemptLedger.Empty, 5, "2026-12-28", 4, 1000);
        Assert.True(first.Accepted);
        var smaller = WaterwheelBucketAttemptRules.Reserve(first.State, 2, "2026-12-28", 5, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("waterwheel-bucket-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(WaterwheelBucketAttemptRules.Reserve(first.State, 6, "2026-12-28", 5, 1001).Accepted);
    }
}
