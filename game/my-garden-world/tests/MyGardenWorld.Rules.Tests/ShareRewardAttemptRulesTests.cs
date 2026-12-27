using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class ShareRewardAttemptRulesTests
{
    private const string Day = "2026-12-27";

    [Fact]
    public void Reserve_consumes_target_and_daily_budget_before_any_dispatch_and_respects_kind_caps()
    {
        var level = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, Day);
        Assert.Equal(0, level.AttemptsToday); Assert.Empty(level.ConsumedTargetIds); Assert.False(ShareRewardAttemptRules.IsBlocked(level));
        var reserved = ShareRewardAttemptRules.Reserve(level, ShareRewardKind.LevelUp, Day, 6);
        Assert.True(reserved.Accepted); Assert.Equal("share-attempt-reserved", reserved.Reason); Assert.Equal(1, reserved.State!.AttemptsToday); Assert.Equal([6L], reserved.State.ConsumedTargetIds); Assert.True(ShareRewardAttemptRules.IsBlocked(reserved.State)); Assert.Equal(ShareRewardAttemptPhase.Pending, reserved.State.PendingPhase);
        Assert.False(ShareRewardAttemptRules.Reserve(reserved.State, ShareRewardKind.LevelUp, Day, 7).Accepted);
        Assert.Equal("share-attempt-pending-blocks", ShareRewardAttemptRules.Reserve(reserved.State, ShareRewardKind.LevelUp, Day, 7).Reason);
        for (var i = 1; i <= 2; i++)
        {
            var next = reserved.State! with { PendingTargetId = null, PendingPhase = ShareRewardAttemptPhase.Pending };
            reserved = ShareRewardAttemptRules.Reserve(next, ShareRewardKind.LevelUp, Day, 6L + i);
            Assert.True(reserved.Accepted);
        }
        var full = reserved.State! with { PendingTargetId = null, PendingPhase = ShareRewardAttemptPhase.Pending };
        Assert.Equal("share-attempt-daily-limit", ShareRewardAttemptRules.Reserve(full, ShareRewardKind.LevelUp, Day, 99).Reason);
        Assert.Equal(5, ShareRewardAttemptRules.DailyLimit(ShareRewardKind.FlowerArtFirst)); Assert.Equal(3, ShareRewardAttemptRules.DailyLimit(ShareRewardKind.Cultivation)); Assert.Equal(0, ShareRewardAttemptRules.DailyLimit((ShareRewardKind)0));
        Assert.Equal("share-attempt-kind-mismatch", ShareRewardAttemptRules.Reserve(level, ShareRewardKind.FlowerArtFirst, Day, 1).Reason);
    }

    [Fact]
    public void Only_inflight_can_settle_and_unknown_remains_blocking_while_known_terminal_releases_pending()
    {
        var reserved = ShareRewardAttemptRules.Reserve(ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.Cultivation, Day), ShareRewardKind.Cultivation, Day, 23001).State!;
        Assert.Equal("share-attempt-phase-not-in-flight", ShareRewardAttemptRules.Settle(reserved, ShareRewardAttemptPhase.Confirmed).Reason);
        var flight = ShareRewardAttemptRules.MarkInFlight(reserved); Assert.True(flight.Accepted); Assert.Equal(ShareRewardAttemptPhase.InFlight, flight.State!.PendingPhase);
        Assert.False(ShareRewardAttemptRules.MarkInFlight(flight.State).Accepted);
        foreach (var terminal in new[] { ShareRewardAttemptPhase.Pending, ShareRewardAttemptPhase.InFlight, (ShareRewardAttemptPhase)99 })
            Assert.Equal("share-attempt-outcome-invalid", ShareRewardAttemptRules.Settle(flight.State, terminal).Reason);
        var rejected = ShareRewardAttemptRules.Settle(flight.State, ShareRewardAttemptPhase.BusinessRejected); Assert.True(rejected.Accepted); Assert.Null(rejected.State!.PendingTargetId); Assert.Equal(1, rejected.State.AttemptsToday); Assert.Contains(23001L, rejected.State.ConsumedTargetIds); Assert.False(ShareRewardAttemptRules.IsBlocked(rejected.State));
        var next = ShareRewardAttemptRules.Reserve(rejected.State, ShareRewardKind.Cultivation, Day, 23002); Assert.True(next.Accepted); Assert.Equal("share-attempt-target-used", ShareRewardAttemptRules.Reserve(rejected.State, ShareRewardKind.Cultivation, Day, 23001).Reason);
        var unknownFlight = ShareRewardAttemptRules.MarkInFlight(next.State).State!;
        var unknown = ShareRewardAttemptRules.Settle(unknownFlight, ShareRewardAttemptPhase.Unknown); Assert.True(unknown.Accepted); Assert.Equal(23002, unknown.State!.PendingTargetId); Assert.Equal(ShareRewardAttemptPhase.Unknown, unknown.State.PendingPhase);
        Assert.Equal("share-attempt-outcome-unknown", ShareRewardAttemptRules.Reserve(unknown.State, ShareRewardKind.Cultivation, Day, 23003).Reason); Assert.False(ShareRewardAttemptRules.MarkInFlight(unknown.State).Accepted); Assert.False(ShareRewardAttemptRules.Settle(unknown.State, ShareRewardAttemptPhase.Confirmed).Accepted);
        Assert.Equal("share-attempt-pending-blocks-rollover", ShareRewardAttemptRules.RollToDay(unknown.State, "2026-12-28").Reason);
        var rolled = ShareRewardAttemptRules.RollToDay(rejected.State, "2026-12-28"); Assert.True(rolled.Accepted); Assert.Equal("share-attempt-day-rolled", rolled.Reason); Assert.Equal(0, rolled.State!.AttemptsToday); Assert.Contains(23001L, rolled.State.ConsumedTargetIds);
        Assert.Equal("share-attempt-target-used", ShareRewardAttemptRules.Reserve(rolled.State, ShareRewardKind.Cultivation, "2026-12-28", 23001).Reason);
        var otherDay = ShareRewardAttemptRules.Reserve(rolled.State, ShareRewardKind.Cultivation, "2026-12-28", 23002); Assert.True(otherDay.Accepted); Assert.Equal(1, otherDay.State!.AttemptsToday);
        Assert.Equal("share-attempt-day-mismatch", ShareRewardAttemptRules.Reserve(rolled.State, ShareRewardKind.Cultivation, "2026-12-27", 23003).Reason);
        Assert.Equal("share-attempt-day-not-forward", ShareRewardAttemptRules.RollToDay(rolled.State, "2026-12-27").Reason);
        Assert.Equal("share-attempt-day-not-forward", ShareRewardAttemptRules.RollToDay(rolled.State, "2026-12-28").Reason);
    }

    [Fact]
    public void Invalid_states_days_targets_and_malformed_inputs_fail_closed()
    {
        var state = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.FlowerArtFirst, Day);
        Assert.Equal("share-attempt-day-mismatch", ShareRewardAttemptRules.Reserve(state, ShareRewardKind.FlowerArtFirst, "2026-12-28", 4).Reason);
        Assert.Equal("share-attempt-target-invalid", ShareRewardAttemptRules.Reserve(state, ShareRewardKind.FlowerArtFirst, Day, 0).Reason);
        Assert.False(ShareRewardAttemptRules.IsValid(state with { AttemptsToday = -1 }));
        Assert.False(ShareRewardAttemptRules.IsValid(state with { AttemptsToday = 6 }));
        Assert.False(ShareRewardAttemptRules.IsValid(state with { ConsumedTargetIds = [4, 4] }));
        Assert.False(ShareRewardAttemptRules.IsValid(state with { PendingTargetId = 4, PendingPhase = ShareRewardAttemptPhase.Unknown }));
        Assert.False(ShareRewardAttemptRules.IsValid(state with { ConsumedTargetIds = [0], AttemptsToday = 1 }));
        Assert.False(ShareRewardAttemptRules.IsValid(null)); Assert.False(ShareRewardAttemptRules.IsBlocked(null));
        Assert.Equal("share-attempt-ledger-invalid", ShareRewardAttemptRules.Reserve(null, ShareRewardKind.LevelUp, Day, 1).Reason);
        Assert.Throws<ArgumentException>(() => ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, "2026-99-99"));
        Assert.Throws<ArgumentException>(() => ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, "not-a-day"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShareRewardAttemptRules.CreateEmpty((ShareRewardKind)0, Day));
    }
}
