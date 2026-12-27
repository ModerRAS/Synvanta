using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Rules.Tests;

public sealed class ExperienceGuardFollowStateTests
{
    private static ExperienceGuardFollowState AtCeiling(long ceiling, long? last = null) =>
        ExperienceGuardFollowState.Initial(ceiling) with { LastAuthoritativeLevel = last ?? ceiling };

    [Fact]
    public void Safe_authoritative_level_ups_advance_ceiling_and_record_last_observation()
    {
        var start = AtCeiling(10);
        var first = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            start, 11, 100m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Followed, first.Outcome);
        Assert.Equal(11, first.State.CeilingLevel);
        Assert.Equal(11, first.State.LastAuthoritativeLevel);
        Assert.Equal(100m, first.State.LastAuthoritativeExp);
        Assert.False(first.State.Breached);
        Assert.Null(first.State.BreachReason);

        var second = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            first.State, 13, 200m, 1000m, actualExpDelta: 2m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Followed, second.Outcome);
        Assert.Equal(13, second.State.CeilingLevel);
        Assert.Equal(13, second.State.LastAuthoritativeLevel);

        var noHistory = ExperienceGuardFollowState.Initial(10);
        var fromMissing = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            noHistory, 11, 100m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Followed, fromMissing.Outcome);
        Assert.Equal(0, fromMissing.Valve!.JumpLevels);
        Assert.Equal(11, fromMissing.State.CeilingLevel);
    }

    [Fact]
    public void Valve_breach_latches_follow_state_and_later_safe_observations_do_not_clear_it()
    {
        var start = AtCeiling(10);
        var jumped = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            start, 15, 100m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Breached, jumped.Outcome);
        Assert.Equal("experience-guard-auto-follow-level-jump", jumped.Reason);
        Assert.True(jumped.State.Breached);
        Assert.Equal(jumped.Reason, jumped.State.BreachReason);
        Assert.Equal(10, jumped.State.CeilingLevel);
        Assert.Equal(15, jumped.State.LastAuthoritativeLevel);

        var later = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            jumped.State, 15, 100m, 1000m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.AlreadyBreached, later.Outcome);
        Assert.Equal(jumped.State, later.State);
        Assert.True(later.State.Breached);
        Assert.Equal(10, later.State.CeilingLevel);

        var expGain = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), 11, 100m, 1000m, actualExpDelta: 10000m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Breached, expGain.Outcome);
        Assert.Equal("experience-guard-auto-follow-exp-gain-anomaly", expGain.State.BreachReason);

        var mismatch = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), 11, 1000m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Breached, mismatch.Outcome);
        Assert.Equal("experience-guard-auto-follow-exp-level-mismatch", mismatch.State.BreachReason);
    }

    [Fact]
    public void Observation_at_or_below_ceiling_only_records_last_valid_values_and_invalid_or_missing_ceiling_is_safe_noop()
    {
        var untouched = ExperienceGuardFollowState.Initial(10) with { LastAuthoritativeLevel = 8 };
        var below = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            untouched, 9, 50m, 1000m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.NotAboveCeiling, below.Outcome);
        Assert.Equal(10, below.State.CeilingLevel);
        Assert.Equal(9, below.State.LastAuthoritativeLevel);
        Assert.Equal(50m, below.State.LastAuthoritativeExp);
        Assert.False(below.State.Breached);

        var noCeiling = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            ExperienceGuardFollowState.Initial(), 20, 0m, 1000m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.NoCeiling, noCeiling.Outcome);
        Assert.Null(noCeiling.State.CeilingLevel);
        Assert.False(noCeiling.State.Breached);

        var invalid = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), -1, 0m, 1000m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.InvalidObservation, invalid.Outcome);
        Assert.Equal(AtCeiling(10), invalid.State);
        var negativeExp = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), 11, -1m, 1000m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.InvalidObservation, negativeExp.Outcome);
        var negativeRequired = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), 11, 0m, -1m, actualExpDelta: 0m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.InvalidObservation, negativeRequired.Outcome);
    }

    [Fact]
    public void Only_explicit_confirmed_manual_rearm_clears_a_latched_breach_and_resets_history()
    {
        var breached = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            AtCeiling(10), 15, 100m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null).State;
        Assert.True(breached.Breached);

        var unconfirmed = ExperienceGuardFollowStateMachine.TryManualRearm(breached, confirmed: false, 15);
        Assert.Equal("experience-guard-rearm-confirmation-required", unconfirmed.Reason);
        Assert.Equal(breached, unconfirmed.State);
        Assert.True(unconfirmed.State.Breached);

        var negative = ExperienceGuardFollowStateMachine.TryManualRearm(breached, confirmed: true, -1);
        Assert.Equal("experience-guard-rearm-invalid-ceiling", negative.Reason);
        Assert.Equal(breached, negative.State);

        var rearmed = ExperienceGuardFollowStateMachine.TryManualRearm(breached, confirmed: true, 15);
        Assert.Equal("experience-guard-rearm-confirmed", rearmed.Reason);
        Assert.False(rearmed.State.Breached);
        Assert.Null(rearmed.State.BreachReason);
        Assert.Equal(15, rearmed.State.CeilingLevel);
        Assert.Null(rearmed.State.LastAuthoritativeLevel);
        Assert.Null(rearmed.State.LastAuthoritativeExp);

        var follows = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(
            rearmed.State, 16, 50m, 1000m, actualExpDelta: 1m, deduplicatedDelta: null);
        Assert.Equal(FollowStateOutcome.Followed, follows.Outcome);
        Assert.Equal(16, follows.State.CeilingLevel);
    }
}
