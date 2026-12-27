using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class VipUseCardEligibilityRulesTests
{
    private static readonly VipTimingUseCardPolicy Enabled = new(true);
    private static VipUseCardEvidence Ready() => new(1200, 1, VipFactState.No, 0, false, VipFactState.Yes);

    [Fact]
    public void All_explicit_facts_must_pass_after_enabled_window_and_only_then_is_a_further_check_candidate()
    {
        var ok = VipUseCardEligibilityRules.Evaluate(Enabled, Ready()); Assert.True(ok.Eligible); Assert.Equal("vip-use-card-further-checks-candidate", ok.Reason);
        Assert.Equal("vip-use-card-evidence-missing", VipUseCardEligibilityRules.Evaluate(Enabled, null).Reason);
        var defaults = new VipTimingUseCardPolicy(); Assert.Equal("vip-timing-use-card-disabled", VipUseCardEligibilityRules.Evaluate(defaults, Ready()).Reason);
        Assert.Equal("vip-timing-outside-window", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { LocalMinuteOfDay = 1380 }).Reason);
        Assert.Equal("vip-timing-window-policy-invalid", VipUseCardEligibilityRules.Evaluate(new(true, 20, 20), Ready()).Reason);
        Assert.Equal("vip-use-card-run-limit", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { RequestsThisRun = 1 }).Reason);
        Assert.Equal("vip-use-card-run-limit", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { RequestsThisRun = -1 }).Reason);
    }

    [Fact]
    public void Missing_or_zero_card_inventory_unknown_or_active_vip_and_invalid_fact_values_block()
    {
        Assert.Equal("vip-use-card-inventory-unknown", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { Bag1008Quantity = null }).Reason);
        Assert.Equal("vip-use-card-no-card", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { Bag1008Quantity = 0 }).Reason);
        Assert.Equal("vip-use-card-already-active", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { ServerHasActiveVip = VipFactState.Yes }).Reason);
        Assert.Equal("vip-use-card-active-state-unknown", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { ServerHasActiveVip = VipFactState.Unknown }).Reason);
        Assert.Equal("vip-use-card-active-state-unknown", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { ServerHasActiveVip = (VipFactState)99 }).Reason);
        Assert.Equal("vip-use-card-pending-or-cooldown", VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { PendingOrCooldownBlocks = true }).Reason);
    }

    [Fact]
    public void Cross_feature_opportunity_must_be_explicitly_cleared_and_no_success_is_proven_or_recorded()
    {
        foreach (var state in new[] { VipFactState.Unknown, VipFactState.No, (VipFactState)99 })
        {
            var result = VipUseCardEligibilityRules.Evaluate(Enabled, Ready() with { CrossFeatureOpportunityCleared = state });
            Assert.False(result.Eligible); Assert.Equal("vip-use-card-cross-feature-opportunity-uncleared", result.Reason);
        }
    }
}
