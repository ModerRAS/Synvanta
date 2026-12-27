using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Rules.Tests;

public sealed class ExperienceGuardRulesTests
{
    [Fact]
    public void Threshold_uses_decimal_ceiling_and_reserves_exact_percentage_points()
    {
        Assert.True(ExperienceGuardRules.TryCalculateThreshold(1000m, 0.5m, out var line));
        Assert.NotNull(line);
        Assert.Equal(5m, line.ReservedExp);
        Assert.Equal(995m, line.ProtectionLimitExp);
        Assert.Equal(0.5m, line.EffectivePercent);

        Assert.True(ExperienceGuardRules.TryCalculateThreshold(101m, 12.34m, out var other));
        Assert.Equal(13m, other!.ReservedExp);
        Assert.Equal(88m, other.ProtectionLimitExp);

        Assert.True(ExperienceGuardRules.TryCalculateThreshold(1m, 0.01m, out var smallest));
        Assert.Equal(1m, smallest!.ReservedExp);
        Assert.Equal(0m, smallest.ProtectionLimitExp);

        Assert.True(ExperienceGuardRules.TryCalculateThreshold(1000m, 0m, out var zero));
        Assert.Equal(0m, zero!.ReservedExp);
        Assert.Equal(1000m, zero.ProtectionLimitExp);

        Assert.False(ExperienceGuardRules.TryCalculateThreshold(0m, 0.5m, out _));
        Assert.False(ExperienceGuardRules.TryCalculateThreshold(-5m, 0.5m, out _));
        Assert.False(ExperienceGuardRules.TryCalculateThreshold(1000m, -0.01m, out _));
        Assert.False(ExperienceGuardRules.TryCalculateThreshold(1000m, 0.001m, out _));
        Assert.False(ExperienceGuardRules.TryCalculateThreshold(1000m, 12.345m, out _));
    }

    [Fact]
    public void Protect_default_blocks_only_positive_gain_that_reaches_or_crosses_the_line()
    {
        var safe = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 989m, 1000m, 5m);
        Assert.Equal(ExperienceGuardVerdict.Allowed, safe.Verdict);
        Assert.False(safe.Blocked);
        Assert.Equal("experience-allowed", safe.Reason);
        Assert.Equal(994m, safe.ProjectedExp);
        Assert.Equal(5m, safe.ReservedExp);
        Assert.Equal(995m, safe.ProtectionLimitExp);

        var atLine = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 990m, 1000m, 5m);
        Assert.Equal(ExperienceGuardVerdict.Blocked, atLine.Verdict);
        Assert.True(atLine.Blocked);
        Assert.Equal("experience-guard-threshold-reached", atLine.Reason);
        Assert.Equal(995m, atLine.ProjectedExp);

        var crosses = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 994m, 1000m, 1m);
        Assert.True(crosses.Blocked);

        var zeroGain = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 995m, 1000m, 0m);
        Assert.Equal(ExperienceGuardVerdict.Allowed, zeroGain.Verdict);
        Assert.Equal(995m, zeroGain.ProjectedExp);

        var hugeGain = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 0m, 1000m, 1000m);
        Assert.True(hugeGain.Blocked);

        var explicitZero = ExperienceGuardPolicy.Default with { ThresholdPercent = 0m };
        var noLine = ExperienceGuardRules.Evaluate(explicitZero, 999m, 1000m, 100m);
        Assert.Equal(ExperienceGuardVerdict.Allowed, noLine.Verdict);
        Assert.Equal("experience-allowed-zero-threshold", noLine.Reason);
        Assert.Equal(0m, noLine.ReservedExp);
        Assert.Equal(1000m, noLine.ProtectionLimitExp);
    }

    [Fact]
    public void Unknown_or_negative_inputs_block_instead_of_defaulting_to_zero()
    {
        var unknownCurrent = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, null, 1000m, 0m);
        Assert.True(unknownCurrent.Blocked);
        Assert.Equal("account-experience-unknown", unknownCurrent.Reason);

        foreach (var current in new decimal?[] { -1m })
        {
            Assert.Equal("account-experience-unknown", ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, current, 1000m, 0m).Reason);
        }

        foreach (var required in new decimal?[] { null, 0m, -100m })
        {
            var decision = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 0m, required, 0m);
            Assert.True(decision.Blocked);
            Assert.Equal("required-experience-unknown", decision.Reason);
        }

        var missingEstimate = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 0m, 1000m, null);
        Assert.True(missingEstimate.Blocked);
        Assert.Equal("experience-estimate-unknown", missingEstimate.Reason);

        var negativeEstimate = ExperienceGuardRules.Evaluate(ExperienceGuardPolicy.Default, 0m, 1000m, -1m);
        Assert.True(negativeEstimate.Blocked);
        Assert.Equal("experience-estimate-invalid", negativeEstimate.Reason);

        var followZero = new ExperienceGuardPolicy(ExperienceGuardMode.Follow, 0.5m);
        Assert.True(ExperienceGuardRules.Evaluate(followZero, null, 1000m, 1m).Blocked);
        Assert.True(ExperienceGuardRules.Evaluate(followZero, 0m, null, 1m).Blocked);
        Assert.True(ExperienceGuardRules.Evaluate(followZero, 0m, 1000m, null).Blocked);
        Assert.True(ExperienceGuardRules.Evaluate(followZero, 0m, 1000m, -1m).Blocked);
    }

    [Fact]
    public void Policy_normalization_falls_back_to_protect_and_half_percent_and_follow_forces_zero()
    {
        var missing = ExperienceGuardPolicy.Normalize(null, null);
        Assert.Equal(ExperienceGuardMode.Protect, missing.Mode);
        Assert.Equal(0.5m, missing.ThresholdPercent);
        foreach (var invalidMode in new[] { "", "PROTECT", "follow ", "unknown", "relaxed" })
        {
            Assert.Equal(ExperienceGuardMode.Protect, ExperienceGuardPolicy.NormalizeMode(invalidMode));
        }

        Assert.Equal(ExperienceGuardMode.Follow, ExperienceGuardPolicy.NormalizeMode("follow"));
        Assert.Equal(0m, ExperienceGuardPolicy.Normalize("follow", 12.34m).EffectiveThresholdPercent);
        Assert.Equal(12.34m, ExperienceGuardPolicy.Normalize("protect", 12.34m).EffectiveThresholdPercent);
        Assert.Equal(0m, ExperienceGuardPolicy.Normalize("protect", 0m).ThresholdPercent);

        foreach (var invalid in new decimal?[] { -0.01m, 0.001m, 12.345m, null })
        {
            Assert.Equal(0.5m, ExperienceGuardPolicy.Normalize("protect", invalid).ThresholdPercent);
        }

        Assert.False(ExperienceGuardPolicy.IsValidThresholdPercent(decimal.MaxValue));

        var follow = ExperienceGuardPolicy.Normalize("follow", 12.34m);
        var bypassesLine = ExperienceGuardRules.Evaluate(follow, 999m, 1000m, 100m);
        Assert.Equal(ExperienceGuardVerdict.Allowed, bypassesLine.Verdict);
        Assert.Equal(0m, bypassesLine.EffectivePercent);
        Assert.Equal("experience-allowed-zero-threshold", bypassesLine.Reason);
        Assert.Equal(1000m, bypassesLine.ProtectionLimitExp);
        Assert.Equal(0m, bypassesLine.ReservedExp);
    }
}
