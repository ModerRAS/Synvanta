using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class VipActivationTimingRulesTests
{
    private const long Hour = 3_600_000; private const long End = 0;
    private static VipActivationTimingEvidence At(long remaining) => new(100 * Hour - remaining, 100 * Hour, VipFactState.No);
    private static readonly VipActivationTimingPolicy Enabled = new(true);

    [Fact]
    public void Default_disabled_null_policy_evidence_and_non_inactive_vip_fail_closed()
    {
        Assert.False(new VipActivationTimingPolicy().Enabled); Assert.Equal("vip-activation-disabled", VipActivationTimingRules.Evaluate(new(), At(1 * Hour)).Reason); Assert.False(VipActivationTimingRules.Evaluate(new(), At(1 * Hour)).Eligible);
        Assert.Equal("vip-activation-policy-missing", VipActivationTimingRules.Evaluate(null, At(1 * Hour)).Reason);
        Assert.Equal("vip-activation-evidence-missing", VipActivationTimingRules.Evaluate(Enabled, null).Reason);
        Assert.Equal("vip-activation-already-active", VipActivationTimingRules.Evaluate(Enabled, At(1 * Hour) with { VipActive = VipFactState.Yes }).Reason);
        Assert.Equal("vip-activation-state-unknown", VipActivationTimingRules.Evaluate(Enabled, At(1 * Hour) with { VipActive = VipFactState.Unknown }).Reason);
        Assert.Equal("vip-activation-state-unknown", VipActivationTimingRules.Evaluate(Enabled, At(1 * Hour) with { VipActive = (VipFactState)99 }).Reason);
    }

    [Fact]
    public void Remaining_time_must_be_inclusive_thirty_minutes_through_four_hours_before_end()
    {
        Assert.Equal(30 * 60 * 1000L, VipActivationTimingRules.MinBeforeEndMs); Assert.Equal(4 * Hour, VipActivationTimingRules.MaxBeforeEndMs); Assert.Equal(30 * 60 * 1000L, VipActivationTimingRules.RequiredPostSwitchCoverageMs); Assert.Equal(24 * Hour, VipActivationTimingRules.AssumedActivationDurationMs);
        foreach (var remaining in new[] { 30 * 60 * 1000L, 1 * Hour, 4 * Hour })
        {
            var result = VipActivationTimingRules.Evaluate(Enabled, At(remaining)); Assert.True(result.Eligible); Assert.Equal(remaining, result.RemainingBeforeEndMs); Assert.Equal("vip-activation-timing-necessary-gate-candidate", result.Reason);
        }
        foreach (var remaining in new[] { 30 * 60 * 1000L - 1, 4 * Hour + 1, 24 * Hour })
        {
            var result = VipActivationTimingRules.Evaluate(Enabled, At(remaining)); Assert.False(result.Eligible); Assert.Equal("vip-activation-outside-window", result.Reason); Assert.Equal(remaining, result.RemainingBeforeEndMs);
        }
    }

    [Fact]
    public void Invalid_or_ended_times_and_unprovable_coverage_fail_without_becoming_candidates()
    {
        Assert.Equal("vip-activation-time-invalid", VipActivationTimingRules.Evaluate(Enabled, new(0, 100 * Hour, VipFactState.No)).Reason);
        Assert.Equal("vip-activation-time-invalid", VipActivationTimingRules.Evaluate(Enabled, new(100 * Hour, -1, VipFactState.No)).Reason);
        Assert.Equal("vip-activation-window-ended-or-invalid", VipActivationTimingRules.Evaluate(Enabled, new(100 * Hour, 100 * Hour, VipFactState.No)).Reason);
        Assert.Equal("vip-activation-window-ended-or-invalid", VipActivationTimingRules.Evaluate(Enabled, new(100 * Hour + 1, 100 * Hour, VipFactState.No)).Reason);
        var overflow = VipActivationTimingRules.Evaluate(Enabled, new(long.MaxValue - Hour, long.MaxValue, VipFactState.No)); Assert.False(overflow.Eligible); Assert.Equal("vip-activation-coverage-unknown", overflow.Reason);
        Assert.Equal("vip-activation-already-active", VipActivationTimingRules.Evaluate(Enabled, new(long.MaxValue - Hour, 1, VipFactState.Yes)).Reason);
    }
}
