using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Rules.Tests;

public sealed class ExperienceGuardFollowTests
{
    [Fact]
    public void Policy_validation_falls_back_to_documented_five_and_ten_defaults()
    {
        var defaults = ExperienceGuardFollowPolicy.Default;
        Assert.Equal(5, defaults.MaxLevelJump);
        Assert.Equal(10m, defaults.MaxExpMultiplier);
        Assert.Equal(5, ExperienceGuardFollowPolicy.NormalizeMaxLevelJump(null));
        Assert.Equal(5, ExperienceGuardFollowPolicy.NormalizeMaxLevelJump(0));
        Assert.Equal(5, ExperienceGuardFollowPolicy.NormalizeMaxLevelJump(-2));
        Assert.Equal(1, ExperienceGuardFollowPolicy.NormalizeMaxLevelJump(1));
        Assert.Equal(77, ExperienceGuardFollowPolicy.NormalizeMaxLevelJump(77));

        Assert.Equal(10m, ExperienceGuardFollowPolicy.NormalizeMaxExpMultiplier(null));
        Assert.Equal(10m, ExperienceGuardFollowPolicy.NormalizeMaxExpMultiplier(0.99m));
        Assert.Equal(10m, ExperienceGuardFollowPolicy.NormalizeMaxExpMultiplier(-1m));
        Assert.Equal(1m, ExperienceGuardFollowPolicy.NormalizeMaxExpMultiplier(1m));
        Assert.Equal(2.5m, ExperienceGuardFollowPolicy.NormalizeMaxExpMultiplier(2.5m));
        var normalized = ExperienceGuardFollowPolicy.Normalize(0, 0.5m);
        Assert.Equal(5, normalized.MaxLevelJump);
        Assert.Equal(10m, normalized.MaxExpMultiplier);
    }

    [Fact]
    public void Only_observations_above_the_ceiling_advance_and_default_jump_four_is_safe_five_breaches()
    {
        var atCeiling = Follow(previous: 10, observed: 10, ceiling: 10);
        Assert.Equal(FollowSafetyOutcome.NoAdvance, atCeiling.Outcome);
        Assert.False(atCeiling.ShouldFollow);
        Assert.False(atCeiling.Breached);
        Assert.Equal("experience-guard-auto-follow-not-advanced", atCeiling.Reason);

        var jumpFour = Follow(previous: 10, observed: 14, ceiling: 10);
        Assert.Equal(FollowSafetyOutcome.SafeToFollow, jumpFour.Outcome);
        Assert.True(jumpFour.ShouldFollow);
        Assert.False(jumpFour.Breached);
        Assert.Null(jumpFour.BreachReason);
        Assert.Equal(4, jumpFour.JumpLevels);

        var jumpFive = Follow(previous: 10, observed: 15, ceiling: 10);
        Assert.Equal(FollowSafetyOutcome.BreachedLevelJump, jumpFive.Outcome);
        Assert.True(jumpFive.Breached);
        Assert.False(jumpFive.ShouldFollow);
        Assert.Equal("experience-guard-auto-follow-level-jump", jumpFive.BreachReason);
        Assert.Equal(5, jumpFive.JumpLevels);

        var noPrevious = Follow(previous: null, observed: 20, ceiling: 10);
        Assert.Equal(FollowSafetyOutcome.SafeToFollow, noPrevious.Outcome);
        Assert.Equal(0, noPrevious.JumpLevels);
    }

    [Fact]
    public void Exp_gain_uses_actual_then_nonnegative_legacy_fallback_and_multiplier_boundary()
    {
        Assert.Equal(5m, ExperienceGuardFollowSafety.ResolveEvidenceExpGain(5m, 20000m));
        Assert.Equal(20000m, ExperienceGuardFollowSafety.ResolveEvidenceExpGain(null, 20000m));
        Assert.Equal(7m, ExperienceGuardFollowSafety.ResolveEvidenceExpGain(-1m, 7m));
        Assert.Null(ExperienceGuardFollowSafety.ResolveEvidenceExpGain(-1m, -2m));
        Assert.Null(ExperienceGuardFollowSafety.ResolveEvidenceExpGain(null, null));

        var atMultiplier = Follow(previous: 10, observed: 11, ceiling: 10, current: 100m, required: 1000m, actual: 10000m);
        Assert.Equal(FollowSafetyOutcome.BreachedExpGain, atMultiplier.Outcome);
        Assert.Equal("experience-guard-auto-follow-exp-gain-anomaly", atMultiplier.Reason);
        Assert.Equal(10000m, atMultiplier.ExpGain);

        var below = Follow(previous: 10, observed: 11, ceiling: 10, current: 100m, required: 1000m, actual: 9999.99m);
        Assert.Equal(FollowSafetyOutcome.SafeToFollow, below.Outcome);

        var actualWins = Follow(previous: 10, observed: 11, ceiling: 10, current: 100m, required: 1000m, actual: 5m, deduplicated: 20000m);
        Assert.Equal(FollowSafetyOutcome.SafeToFollow, actualWins.Outcome);
        Assert.Equal(5m, actualWins.ExpGain);

        var legacy = Follow(previous: 10, observed: 11, ceiling: 10, current: 100m, required: 1000m, actual: null, deduplicated: 20000m);
        Assert.Equal(FollowSafetyOutcome.BreachedExpGain, legacy.Outcome);

        var custom = Follow(previous: 10, observed: 11, ceiling: 10, current: 100m, required: 100m, actual: 250m,
            policy: new ExperienceGuardFollowPolicy(5, 2.5m));
        Assert.Equal(FollowSafetyOutcome.BreachedExpGain, custom.Outcome);

        var overflow = Follow(previous: 1, observed: 2, ceiling: 1, current: 0m, required: decimal.MaxValue, actual: decimal.MaxValue);
        Assert.Equal(FollowSafetyOutcome.BreachedExpGain, overflow.Outcome);
    }

    [Fact]
    public void Level_up_with_observed_exp_at_or_above_required_is_mismatch_but_missing_values_are_not_invented()
    {
        var mismatch = Follow(previous: 10, observed: 11, ceiling: 10, current: 1000m, required: 1000m, actual: 1m);
        Assert.Equal(FollowSafetyOutcome.BreachedExpLevelMismatch, mismatch.Outcome);
        Assert.Equal("experience-guard-auto-follow-exp-level-mismatch", mismatch.Reason);

        var belowRequired = Follow(previous: 10, observed: 11, ceiling: 10, current: 999.99m, required: 1000m, actual: 1m);
        Assert.Equal(FollowSafetyOutcome.SafeToFollow, belowRequired.Outcome);

        foreach (var (current, required) in new (decimal?, decimal?)[] { (null, 1000m), (1000m, null), (1000m, 0m), (-1m, 1000m) })
        {
            var decision = Follow(previous: 10, observed: 11, ceiling: 10, current: current, required: required, actual: null);
            Assert.Equal(FollowSafetyOutcome.SafeToFollow, decision.Outcome);
            Assert.False(decision.Breached);
        }
    }

    private static FollowSafetyValveDecision Follow(
        long? previous,
        long observed,
        long? ceiling,
        decimal? current = null,
        decimal? required = null,
        decimal? actual = null,
        decimal? deduplicated = null,
        ExperienceGuardFollowPolicy? policy = null) =>
        ExperienceGuardFollowSafety.Evaluate(previous, observed, ceiling, current, required, actual, deduplicated, policy);
}
