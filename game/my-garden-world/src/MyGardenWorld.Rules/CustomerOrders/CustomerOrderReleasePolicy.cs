namespace MyGardenWorld.Rules.CustomerOrders;

[Flags]
public enum CustomerOrderRewardMask
{
    None = 0,
    Tier1 = 1,
    Tier2 = 2,
    Tier3 = 4,
    All = Tier1 | Tier2 | Tier3,
}

public sealed record CustomerOrderReleasePolicy(bool AutoFlowEnabled = false, CustomerOrderRewardMask ReleaseMask = CustomerOrderRewardMask.All);

public sealed record CustomerOrderReleaseDecision(bool MayProceedToInventoryChecks, string Reason);

public sealed record CustomerOrderRewardMaskParse(CustomerOrderRewardMask Mask, bool IsValid, string? Error);

/// <summary>
/// Pure reward-tier release filter. It never rejects or submits an order, and AutoFlowEnabled=false default
/// keeps every order pending even when the configured release mask allows its tier. Reject is intentionally absent.
/// </summary>
public static class CustomerOrderReleasePolicyRules
{
    public static CustomerOrderRewardMaskParse ParseMask(long rawMask)
    {
        if (rawMask is < 0 or > 7) return new(CustomerOrderRewardMask.None, false, "customer-order-release-mask-invalid");
        if ((rawMask & ~7L) != 0) return new(CustomerOrderRewardMask.None, false, "customer-order-release-mask-invalid");
        return new((CustomerOrderRewardMask)rawMask, true, null);
    }

    public static CustomerOrderReleaseDecision Evaluate(CustomerOrderReleasePolicy? policy, int? rewardTier)
    {
        if (policy is null) return Blocked("customer-order-release-policy-missing");
        if (((int)policy.ReleaseMask & ~7) != 0) return Blocked("customer-order-release-mask-invalid");
        if (!policy.AutoFlowEnabled) return Blocked("customer-order-auto-flow-disabled");
        var bit = rewardTier switch { 1 => CustomerOrderRewardMask.Tier1, 2 => CustomerOrderRewardMask.Tier2, 3 => CustomerOrderRewardMask.Tier3, _ => CustomerOrderRewardMask.None };
        if (bit == CustomerOrderRewardMask.None) return Blocked("customer-order-reward-tier-unknown");
        if ((policy.ReleaseMask & bit) == 0) return Blocked("customer-order-reward-not-released");
        return new(true, "customer-order-reward-released-for-inventory-checks");
    }

    private static CustomerOrderReleaseDecision Blocked(string reason) => new(false, reason);
}
