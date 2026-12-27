namespace MyGardenWorld.Rules.VipTiming;

public sealed record MonthFlowerPurchasePolicy(bool Enabled = false, long MaxPriceYuanbao = 168, long? ExpectedFlowerId = null)
{
    public const long InitialHardPriceLimit = 168;
}

public enum MonthFlowerLedgerStatus
{
    Unknown = 0, Clean = 1, ConfirmedOtherFlower = 2, ConfirmedCurrentFlower = 3, Pending = 4,
    InFlight = 5, Rejected = 6, DeliveryUnknown = 7, LockBusy = 8, Corrupt = 9,
}

public sealed record MonthFlowerPurchaseEvidence(
    bool SnapshotFresh,
    long? FlowerId,
    long? OfferPriceYuanbao,
    VipFactState OfferInSale,
    VipFactState CurrencyIsYuanbao,
    long? BuyCount,
    VipFactState VipActive,
    long? YuanbaoBalance,
    int AttemptsThisCycle,
    MonthFlowerLedgerStatus LedgerStatus);

public sealed record MonthFlowerPurchaseEligibility(bool Eligible, string Reason);

/// <summary>
/// Pure default-off month-flower purchase candidate check. It reads no sync, clock, config, wallet or ledger and
/// never constructs gs.monthFlower.buy or writes a pending intent. Eligible is only a further-check candidate.
/// </summary>
public static class MonthFlowerPurchaseEligibilityRules
{
    public static MonthFlowerPurchaseEligibility Evaluate(MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence)
    {
        if (policy is null || policy.MaxPriceYuanbao <= 0 || policy.MaxPriceYuanbao > MonthFlowerPurchasePolicy.InitialHardPriceLimit
            || policy.ExpectedFlowerId is <= 0) return Blocked("month-flower-policy-invalid");
        if (!policy.Enabled) return Blocked("month-flower-purchase-disabled");
        if (evidence is null) return Blocked("month-flower-evidence-missing");
        if (!evidence.SnapshotFresh) return Blocked("month-flower-snapshot-not-fresh");
        if (evidence.FlowerId is not { } flowerId || flowerId <= 0) return Blocked("month-flower-id-invalid");
        if (policy.ExpectedFlowerId is { } expected && expected != flowerId) return Blocked("month-flower-id-mismatch");
        if (evidence.OfferPriceYuanbao is not { } price || price <= 0) return Blocked("month-flower-price-invalid");
        if (price > policy.MaxPriceYuanbao) return Blocked("month-flower-price-limit-exceeded");
        if (evidence.OfferInSale != VipFactState.Yes) return Blocked("month-flower-not-on-sale");
        if (evidence.CurrencyIsYuanbao != VipFactState.Yes) return Blocked("month-flower-currency-not-yuanbao");
        if (evidence.BuyCount is not 0) return Blocked("month-flower-buy-count-not-zero-or-unknown");
        if (evidence.VipActive != VipFactState.Yes) return Blocked("month-flower-vip-not-explicitly-active");
        if (evidence.YuanbaoBalance is not { } balance || balance < 0) return Blocked("month-flower-balance-unknown-or-invalid");
        if (balance < price) return Blocked("month-flower-balance-insufficient");
        if (evidence.AttemptsThisCycle != 0) return Blocked("month-flower-cycle-attempt-limit-or-invalid");
        if (evidence.LedgerStatus == MonthFlowerLedgerStatus.ConfirmedCurrentFlower) return Blocked("month-flower-already-confirmed-current");
        if (evidence.LedgerStatus is not (MonthFlowerLedgerStatus.Clean or MonthFlowerLedgerStatus.ConfirmedOtherFlower))
            return Blocked("month-flower-ledger-not-clean-or-confirmed-other");
        return new(true, "month-flower-purchase-further-checks-candidate");
    }

    private static MonthFlowerPurchaseEligibility Blocked(string reason) => new(false, reason);
}
