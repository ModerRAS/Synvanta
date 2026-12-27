using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardActionCooldownRulesTests
{
    private static WeeklyRewardActionIdentity Identity(long task = 30260001) => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: task, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionCooldown Empty(long task = 30260001) => WeeklyRewardActionCooldownRules.Empty(Identity(task));

    [Fact]
    public void Constants_valid_states_and_only_explicit_trusted_time_can_avoid_block()
    {
        Assert.Equal(5, WeeklyRewardActionCooldownRules.MaxClaimsPerRound); Assert.Equal(600_000L, WeeklyRewardActionCooldownRules.FailureCooldownMs);
        var empty = Empty(); Assert.True(WeeklyRewardActionCooldownRules.IsValid(empty)); Assert.Null(empty.BlockedUntilUnixMs); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(empty, 1)); Assert.True(WeeklyRewardActionCooldownRules.IsValid(empty with { BlockedUntilUnixMs = 1 }));
        foreach (var invalid in new WeeklyRewardActionCooldown?[] { null, empty with { Identity = null! }, empty with { Identity = Identity() with { AccountScope = " " } }, empty with { BlockedUntilUnixMs = 0 }, empty with { BlockedUntilUnixMs = -1 }, empty with { BlockedUntilUnixMs = long.MinValue } })
        { Assert.False(WeeklyRewardActionCooldownRules.IsValid(invalid)); Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(invalid, 100)); }
        Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(empty, 0)); Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(empty, -1));
        Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(empty with { BlockedUntilUnixMs = 101 }, 100)); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(empty with { BlockedUntilUnixMs = 100 }, 100)); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(empty with { BlockedUntilUnixMs = 99 }, 100));
    }

    [Fact]
    public void Only_business_rejection_writes_ten_minutes_extends_to_later_and_saturates_without_shortening_or_changing_identity()
    {
        var first = WeeklyRewardActionCooldownRules.RecordBusinessRejection(Empty(), 1000); Assert.True(first.Accepted); Assert.Equal("weekly-reward-business-rejection-recorded", first.Reason); Assert.Equal(601_000, first.State!.BlockedUntilUnixMs); Assert.Equal(Identity(), first.State.Identity);
        var later = WeeklyRewardActionCooldownRules.RecordBusinessRejection(first.State, 1500); Assert.Equal(601_500, later.State!.BlockedUntilUnixMs); var earlier = WeeklyRewardActionCooldownRules.RecordBusinessRejection(later.State, 50); Assert.True(earlier.Accepted); Assert.Equal(later.State, earlier.State);
        var saturated = WeeklyRewardActionCooldownRules.RecordBusinessRejection(Empty(), long.MaxValue); Assert.True(saturated.Accepted); Assert.Equal(long.MaxValue, saturated.State!.BlockedUntilUnixMs); Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(saturated.State, long.MaxValue - 1)); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(saturated.State, long.MaxValue));
        var existing = Empty() with { BlockedUntilUnixMs = 700_000 }; var badClock = WeeklyRewardActionCooldownRules.RecordBusinessRejection(existing, 0); Assert.False(badClock.Accepted); Assert.Equal("weekly-reward-cooldown-clock-invalid", badClock.Reason); Assert.Equal(existing, badClock.State); Assert.False(WeeklyRewardActionCooldownRules.RecordBusinessRejection(existing, -1).Accepted);
        foreach (var invalid in new WeeklyRewardActionCooldown?[] { null, Empty() with { BlockedUntilUnixMs = 0 }, Empty() with { Identity = null! }, Empty() with { Identity = Identity() with { WeeklyTaskId = 0 } } }) { var rejected = WeeklyRewardActionCooldownRules.RecordBusinessRejection(invalid, 1000); Assert.False(rejected.Accepted); Assert.Equal("weekly-reward-cooldown-state-invalid", rejected.Reason); Assert.Null(rejected.State); }
    }

    [Fact]
    public void Expiry_does_not_auto_clear_only_explicit_authoritative_success_clears_same_identity_and_other_actions_stay_independent()
    {
        var rejected = WeeklyRewardActionCooldownRules.RecordBusinessRejection(Empty(), 2000).State!; Assert.Equal(602_000, rejected.BlockedUntilUnixMs); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(rejected, 602_000)); Assert.Equal(602_000, rejected.BlockedUntilUnixMs);
        var cleared = WeeklyRewardActionCooldownRules.RecordAuthoritativeSuccess(rejected); Assert.True(cleared.Accepted); Assert.Equal("weekly-reward-cooldown-cleared", cleared.Reason); Assert.Null(cleared.State!.BlockedUntilUnixMs); Assert.Equal(rejected.Identity, cleared.State.Identity);
        foreach (var invalid in new WeeklyRewardActionCooldown?[] { null, Empty() with { BlockedUntilUnixMs = 0 }, Empty() with { Identity = null! } }) { var r = WeeklyRewardActionCooldownRules.RecordAuthoritativeSuccess(invalid); Assert.False(r.Accepted); Assert.Equal("weekly-reward-cooldown-state-invalid", r.Reason); Assert.Null(r.State); }
        var otherTask = WeeklyRewardActionCooldownRules.RecordBusinessRejection(Empty(30260002), 2000).State!; Assert.Equal(602_000, otherTask.BlockedUntilUnixMs); Assert.NotEqual(rejected.Identity, otherTask.Identity); Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(otherTask, 2000)); Assert.True(WeeklyRewardActionCooldownRules.IsBlocked(rejected, 2000));
        var box = WeeklyRewardActionCooldownRules.RecordBusinessRejection(Empty(), 2000).State! with { Identity = new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0) }; Assert.True(WeeklyRewardActionCooldownRules.IsValid(box)); var clearedBox = WeeklyRewardActionCooldownRules.RecordAuthoritativeSuccess(box); Assert.True(clearedBox.Accepted); Assert.Null(clearedBox.State!.BlockedUntilUnixMs); Assert.Equal(box.Identity, clearedBox.State.Identity);
    }
}
