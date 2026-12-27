using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderReleasePolicyTests
{
    private const CustomerOrderRewardMask All = CustomerOrderRewardMask.All;

    [Fact]
    public void New_policy_defaults_to_disabled_auto_flow_even_with_all_tier_mask_and_invalid_masks_fail_closed()
    {
        var defaults = new CustomerOrderReleasePolicy();
        Assert.False(defaults.AutoFlowEnabled); Assert.Equal(All, defaults.ReleaseMask);
        foreach (var tier in new int?[] { 1, 2, 3, 0, 4, null })
        {
            var result = CustomerOrderReleasePolicyRules.Evaluate(defaults, tier); Assert.False(result.MayProceedToInventoryChecks); Assert.Equal("customer-order-auto-flow-disabled", result.Reason);
        }
        Assert.Equal("customer-order-release-policy-missing", CustomerOrderReleasePolicyRules.Evaluate(null, 1).Reason);
        Assert.Equal("customer-order-release-mask-invalid", CustomerOrderReleasePolicyRules.Evaluate(new(true, (CustomerOrderRewardMask)8), 1).Reason);
        Assert.Equal("customer-order-release-mask-invalid", CustomerOrderReleasePolicyRules.Evaluate(new(true, (CustomerOrderRewardMask)(-1)), 1).Reason);
    }

    [Fact]
    public void Explicit_mask_releases_only_known_tiers_in_bits_and_never_means_submit_or_reject_authorization()
    {
        var mask3 = new CustomerOrderReleasePolicy(true, CustomerOrderRewardMask.Tier1 | CustomerOrderRewardMask.Tier2);
        Assert.True(CustomerOrderReleasePolicyRules.Evaluate(mask3, 1).MayProceedToInventoryChecks); Assert.True(CustomerOrderReleasePolicyRules.Evaluate(mask3, 2).MayProceedToInventoryChecks);
        var notReleased = CustomerOrderReleasePolicyRules.Evaluate(mask3, 3); Assert.False(notReleased.MayProceedToInventoryChecks); Assert.Equal("customer-order-reward-not-released", notReleased.Reason);
        var zero = new CustomerOrderReleasePolicy(true, CustomerOrderRewardMask.None);
        foreach (var tier in new int?[] { 1, 2, 3 })
        {
            var result = CustomerOrderReleasePolicyRules.Evaluate(zero, tier); Assert.False(result.MayProceedToInventoryChecks); Assert.Equal("customer-order-reward-not-released", result.Reason);
        }
        foreach (var bad in new int?[] { null, 0, 4, -1, 99 })
        {
            var result = CustomerOrderReleasePolicyRules.Evaluate(new(true, All), bad); Assert.False(result.MayProceedToInventoryChecks); Assert.Equal("customer-order-reward-tier-unknown", result.Reason);
        }
        var allowed = CustomerOrderReleasePolicyRules.Evaluate(new(true, CustomerOrderRewardMask.Tier3), 3);
        Assert.True(allowed.MayProceedToInventoryChecks); Assert.Equal("customer-order-reward-released-for-inventory-checks", allowed.Reason);
    }

    [Fact]
    public void Mask_parser_accepts_only_zero_through_seven_and_preserves_all_bits()
    {
        for (var raw = 0; raw <= 7; raw++)
        {
            var parsed = CustomerOrderReleasePolicyRules.ParseMask(raw); Assert.True(parsed.IsValid); Assert.Null(parsed.Error); Assert.Equal((CustomerOrderRewardMask)raw, parsed.Mask);
        }
        foreach (var raw in new long[] { -1, 8, 9, long.MaxValue, long.MinValue })
        {
            var parsed = CustomerOrderReleasePolicyRules.ParseMask(raw); Assert.False(parsed.IsValid); Assert.Equal(CustomerOrderRewardMask.None, parsed.Mask); Assert.Equal("customer-order-release-mask-invalid", parsed.Error);
        }
        Assert.Equal(3, (int)(CustomerOrderRewardMask.Tier1 | CustomerOrderRewardMask.Tier2));
    }
}
