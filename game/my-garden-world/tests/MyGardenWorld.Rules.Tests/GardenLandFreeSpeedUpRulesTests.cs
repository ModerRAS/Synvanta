using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandFreeSpeedUpRulesTests
{
    private const long Now = 1_800_000_000_000;
    private static GardenLandStateRow Row(long? next, long state = 2, bool mature = false) => new(9, state, next, mature, false);

    [Fact]
    public void Default_policy_is_disabled_even_inside_timing_window_and_bad_policy_fails_closed()
    {
        var policy = new GardenLandFreeSpeedUpPolicy();
        Assert.False(policy.Enabled); Assert.Equal(59_000, policy.ThresholdMilliseconds); Assert.Equal(59_000, GardenLandFreeSpeedUpRules.DefaultThresholdMilliseconds); Assert.Equal(60_000, GardenLandFreeSpeedUpRules.MaxThresholdMilliseconds);
        var disabled = GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + 1_000), Now); Assert.False(disabled.Eligible); Assert.Equal("garden-land-free-speedup-disabled", disabled.Reason); Assert.Null(disabled.RemainingMilliseconds);
        foreach (var bad in new GardenLandFreeSpeedUpPolicy[] { null!, new(true, 0), new(true, -1), new(true, 60_001), new(false, long.MaxValue) })
        {
            var result = GardenLandFreeSpeedUpRules.Evaluate(bad, Row(Now + 1_000), Now); Assert.False(result.Eligible); Assert.Equal("garden-land-free-speedup-policy-invalid", result.Reason);
        }
        Assert.True(new GardenLandFreeSpeedUpPolicy(true, 60_000).ThresholdMilliseconds == 60_000);
        Assert.True(new GardenLandFreeSpeedUpPolicy(true, 1).ThresholdMilliseconds == 1);
    }

    [Fact]
    public void Explicitly_enabled_policy_requires_strictly_positive_remaining_time_not_greater_than_threshold()
    {
        var policy = new GardenLandFreeSpeedUpPolicy(Enabled: true);
        foreach (var (offset, expected) in new[] { (1L, true), (59_000L, true), (59_001L, false) })
        {
            var result = GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + offset), Now); Assert.Equal(expected, result.Eligible); Assert.Equal(offset, result.RemainingMilliseconds);
            Assert.Equal(expected ? "garden-land-free-speedup-timing-candidate" : "garden-land-free-speedup-not-within-window", result.Reason);
        }
        var larger = new GardenLandFreeSpeedUpPolicy(true, 60_000);
        Assert.True(GardenLandFreeSpeedUpRules.Evaluate(larger, Row(Now + 60_000), Now).Eligible); Assert.False(GardenLandFreeSpeedUpRules.Evaluate(larger, Row(Now + 60_001), Now).Eligible);
        Assert.False(GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now), Now).Eligible); Assert.False(GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now - 1), Now).Eligible);
        Assert.False(GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + 1_000, mature: true), Now).Eligible);
    }

    [Fact]
    public void Only_exact_timed_state_with_positive_known_time_and_positive_now_can_be_a_candidate()
    {
        var policy = new GardenLandFreeSpeedUpPolicy(true);
        foreach (var row in new[] { Row(Now + 1_000, state: 1), Row(Now + 1_000, state: 3, mature: true), Row(Now + 1_000, state: 9), Row(null), Row(0), Row(-10), new GardenLandStateRow(0, 2, Now + 1_000, false, false), null! })
        {
            var result = GardenLandFreeSpeedUpRules.Evaluate(policy, row, Now); Assert.False(result.Eligible); Assert.Null(result.RemainingMilliseconds);
        }
        Assert.Equal("garden-land-free-speedup-not-timed-growing", GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + 1_000, state: 1), Now).Reason);
        Assert.Equal("garden-land-free-speedup-next-time-unknown", GardenLandFreeSpeedUpRules.Evaluate(policy, Row(null), Now).Reason);
        Assert.Equal("garden-land-free-speedup-clock-invalid", GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + 1_000), 0).Reason);
        Assert.Equal("garden-land-free-speedup-row-invalid", GardenLandFreeSpeedUpRules.Evaluate(policy, null, Now).Reason);
        var ok = GardenLandFreeSpeedUpRules.Evaluate(policy, Row(Now + 1_000), Now); Assert.True(ok.Eligible); Assert.Equal(1_000, ok.RemainingMilliseconds);
    }
}
