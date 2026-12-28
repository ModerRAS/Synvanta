using System.Collections.Immutable;
using MyGardenWorld.Rules.WeeklyRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardClaimAttemptRulesTests
{
    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:42", 1000);
        Assert.True(reserved.Accepted);
        var pending = WeeklyRewardClaimAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = WeeklyRewardClaimAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(WeeklyRewardClaimAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_claim_week_and_duplicate_id_rejected()
    {
        var first = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1000);
        Assert.Equal("weekly-reward-claim-attempt-id-already-recorded", WeeklyRewardClaimAttemptRules.Reserve(first.State, 1, "2026-W52", WeeklyRewardClaimFamily.RoadNode, "road:9", 1001).Reason);
        Assert.Equal("weekly-reward-claim-attempt-claim-week-already-attempted", WeeklyRewardClaimAttemptRules.Reserve(first.State, 2, "2026-W52", WeeklyRewardClaimFamily.SysLevel, "box:2", 1001).Reason);
        Assert.True(WeeklyRewardClaimAttemptRules.Reserve(first.State, 2, "2026-W53", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.RoadNode, "road:9", 1000);
        Assert.Equal("weekly-reward-claim-attempt-not-pending", WeeklyRewardClaimAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = WeeklyRewardClaimAttemptRules.MarkPending(reserved.State, 1);
        var rejected = WeeklyRewardClaimAttemptRules.MarkRejected(pending.State, 1, WeeklyRewardClaimRejectionCategory.AlreadyClaimed);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)WeeklyRewardClaimRejectionCategory.AlreadyClaimed, rejected.State.Entries[0].Rejection);
        Assert.False(WeeklyRewardClaimAttemptRules.IsValid(Ledger(new WeeklyRewardClaimAttemptEntry(1, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1000, WeeklyRewardClaimAttemptPhase.Reserved, 0))));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValid(Ledger(new WeeklyRewardClaimAttemptEntry(1, "2026-W52", (WeeklyRewardClaimFamily)9, "box:2", 1000, WeeklyRewardClaimAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_claim_keys_for_week()
    {
        var first = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:42", 1000);
        var second = WeeklyRewardClaimAttemptRules.Reserve(first.State, 2, "2026-W52", WeeklyRewardClaimFamily.RoadNode, "road:9", 1001);
        var pending = WeeklyRewardClaimAttemptRules.MarkPending(second.State, 2);
        var locked = WeeklyRewardClaimAttemptRules.MarkLockedUnknown(pending.State, 2);
        var attempted = WeeklyRewardClaimAttemptRules.AttemptedClaimKeysForWeek(locked.State, "2026-W52");
        Assert.Equal(2, attempted.Count); Assert.Equal("road:9", attempted[0]); Assert.Equal("task:42", attempted[1]);
        Assert.Single(WeeklyRewardClaimAttemptRules.LockedClaimKeysForWeek(locked.State, "2026-W52"), "road:9");
        Assert.Empty(WeeklyRewardClaimAttemptRules.AttemptedClaimKeysForWeek(locked.State, "2026-W53"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 5, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:42", 1000);
        Assert.True(first.Accepted);
        var smaller = WeeklyRewardClaimAttemptRules.Reserve(first.State, 2, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1001);
        Assert.False(smaller.Accepted); Assert.Equal("weekly-reward-claim-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        var next = WeeklyRewardClaimAttemptRules.Reserve(first.State, 6, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1001);
        Assert.True(next.Accepted); Assert.True(WeeklyRewardClaimAttemptRules.IsValid(next.State));
    }
}
