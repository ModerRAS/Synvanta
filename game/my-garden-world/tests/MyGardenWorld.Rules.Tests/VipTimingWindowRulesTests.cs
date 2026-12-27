using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class VipTimingWindowRulesTests
{
    [Fact]
    public void Default_policy_is_disabled_and_invalid_policy_or_minute_fails_closed_before_checks()
    {
        var defaults = new VipTimingUseCardPolicy();
        Assert.False(defaults.Enabled); Assert.Equal(1200, defaults.WindowStartMinute); Assert.Equal(1380, defaults.WindowEndMinute);
        Assert.Equal(1200, VipTimingWindowRules.DefaultWindowStartMinute); Assert.Equal(1380, VipTimingWindowRules.DefaultWindowEndMinute); Assert.Equal(1440, VipTimingWindowRules.MinutesPerDay);
        var disabled = VipTimingWindowRules.Evaluate(defaults, 1300); Assert.False(disabled.InConfiguredWindow); Assert.False(disabled.EnabledForFurtherChecks); Assert.Equal("vip-timing-use-card-disabled", disabled.Reason);
        foreach (var bad in new VipTimingUseCardPolicy[] { null!, new(true, -1, 100), new(true, 0, 1441), new(true, 100, 100), new(true, 200, 100), new(false, 200, 100) })
            Assert.Equal("vip-timing-window-policy-invalid", VipTimingWindowRules.Evaluate(bad, 1300).Reason);
        foreach (var badMinute in new[] { -1, 1440, int.MaxValue, int.MinValue })
            Assert.Equal("vip-timing-local-minute-invalid", VipTimingWindowRules.Evaluate(new(true), badMinute).Reason);
    }

    [Fact]
    public void Explicit_enable_accepts_start_inclusive_and_end_exclusive_only_and_is_not_action_authorization()
    {
        var policy = new VipTimingUseCardPolicy(Enabled: true);
        var atStart = VipTimingWindowRules.Evaluate(policy, 1200); Assert.True(atStart.InConfiguredWindow); Assert.True(atStart.EnabledForFurtherChecks); Assert.Equal("vip-timing-inside-window-for-further-checks", atStart.Reason);
        Assert.True(VipTimingWindowRules.Evaluate(policy, 1379).InConfiguredWindow);
        var atEnd = VipTimingWindowRules.Evaluate(policy, 1380); Assert.False(atEnd.InConfiguredWindow); Assert.False(atEnd.EnabledForFurtherChecks); Assert.Equal("vip-timing-outside-window", atEnd.Reason);
        Assert.False(VipTimingWindowRules.Evaluate(policy, 1199).InConfiguredWindow); Assert.False(VipTimingWindowRules.Evaluate(policy, 0).InConfiguredWindow);
    }

    [Fact]
    public void Explicit_custom_bounds_are_not_environment_defaults_and_edge_day_bounds_are_valid_configuration_only()
    {
        var custom = new VipTimingUseCardPolicy(true, 0, 1440);
        Assert.True(VipTimingWindowRules.Evaluate(custom, 0).InConfiguredWindow); Assert.True(VipTimingWindowRules.Evaluate(custom, 1439).InConfiguredWindow);
        var empty = new VipTimingUseCardPolicy(true, 10, 10); Assert.Equal("vip-timing-window-policy-invalid", VipTimingWindowRules.Evaluate(empty, 10).Reason);
        var singleMinute = new VipTimingUseCardPolicy(true, 10, 11); Assert.True(VipTimingWindowRules.Evaluate(singleMinute, 10).InConfiguredWindow); Assert.False(VipTimingWindowRules.Evaluate(singleMinute, 11).InConfiguredWindow);
        Assert.False(VipTimingWindowRules.Evaluate(new VipTimingUseCardPolicy(false, 0, 1440), 0).EnabledForFurtherChecks);
    }
}
