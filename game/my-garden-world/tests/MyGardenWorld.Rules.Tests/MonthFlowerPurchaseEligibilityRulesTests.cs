using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class MonthFlowerPurchaseEligibilityRulesTests
{
    private static readonly MonthFlowerPurchasePolicy Enabled = new(true);
    private static MonthFlowerPurchaseEvidence Ready() => new(true, 23001, 100, VipFactState.Yes, VipFactState.Yes, 0, VipFactState.Yes, 500, 0, MonthFlowerLedgerStatus.Clean);

    [Fact]
    public void Default_disabled_and_invalid_policy_or_nonfresh_unknown_evidence_blocks_before_candidate()
    {
        var defaults = new MonthFlowerPurchasePolicy(); Assert.False(defaults.Enabled); Assert.Equal(168, defaults.MaxPriceYuanbao); Assert.Null(defaults.ExpectedFlowerId); Assert.Equal(168, MonthFlowerPurchasePolicy.InitialHardPriceLimit);
        Assert.Equal("month-flower-purchase-disabled", MonthFlowerPurchaseEligibilityRules.Evaluate(defaults, Ready()).Reason);
        foreach (var bad in new MonthFlowerPurchasePolicy[] { null!, new(true, 0), new(true, -1), new(true, 169), new(true, 168, 0), new(true, 168, -1) })
            Assert.Equal("month-flower-policy-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(bad, Ready()).Reason);
        Assert.Equal("month-flower-evidence-missing", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, null).Reason);
        Assert.Equal("month-flower-snapshot-not-fresh", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { SnapshotFresh = false }).Reason);
        Assert.Equal("month-flower-id-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { FlowerId = null }).Reason);
        Assert.Equal("month-flower-price-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { OfferPriceYuanbao = 0 }).Reason);
        Assert.Equal("month-flower-balance-unknown-or-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { YuanbaoBalance = null }).Reason);
        Assert.Equal("month-flower-balance-unknown-or-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { YuanbaoBalance = -1 }).Reason);
    }

    [Fact]
    public void Every_purchase_fact_must_pass_and_price_at_cap_or_balance_equal_is_allowed()
    {
        var ok = MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready()); Assert.True(ok.Eligible); Assert.Equal("month-flower-purchase-further-checks-candidate", ok.Reason);
        Assert.Equal("month-flower-id-mismatch", MonthFlowerPurchaseEligibilityRules.Evaluate(new(true, 168, 23002), Ready()).Reason);
        Assert.True(MonthFlowerPurchaseEligibilityRules.Evaluate(new(true, 168, 23001), Ready() with { OfferPriceYuanbao = 168, YuanbaoBalance = 168 }).Eligible);
        Assert.Equal("month-flower-price-limit-exceeded", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { OfferPriceYuanbao = 169 }).Reason);
        Assert.Equal("month-flower-not-on-sale", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { OfferInSale = VipFactState.No }).Reason);
        Assert.Equal("month-flower-not-on-sale", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { OfferInSale = VipFactState.Unknown }).Reason);
        Assert.Equal("month-flower-currency-not-yuanbao", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { CurrencyIsYuanbao = VipFactState.No }).Reason);
        Assert.Equal("month-flower-buy-count-not-zero-or-unknown", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { BuyCount = 1 }).Reason);
        Assert.Equal("month-flower-buy-count-not-zero-or-unknown", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { BuyCount = null }).Reason);
        Assert.Equal("month-flower-vip-not-explicitly-active", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { VipActive = VipFactState.Unknown }).Reason);
        Assert.Equal("month-flower-balance-insufficient", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { YuanbaoBalance = 99 }).Reason);
        Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { AttemptsThisCycle = 1 }).Reason);
        Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { AttemptsThisCycle = -1 }).Reason);
    }

    [Fact]
    public void Only_clean_or_confirmed_other_ledger_admits_candidates_and_all_other_states_block()
    {
        Assert.True(MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { LedgerStatus = MonthFlowerLedgerStatus.ConfirmedOtherFlower }).Eligible);
        Assert.Equal("month-flower-already-confirmed-current", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { LedgerStatus = MonthFlowerLedgerStatus.ConfirmedCurrentFlower }).Reason);
        foreach (var state in new[] { MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerStatus.Pending, MonthFlowerLedgerStatus.InFlight, MonthFlowerLedgerStatus.Rejected, MonthFlowerLedgerStatus.DeliveryUnknown, MonthFlowerLedgerStatus.LockBusy, MonthFlowerLedgerStatus.Corrupt, (MonthFlowerLedgerStatus)99 })
            Assert.Equal("month-flower-ledger-not-clean-or-confirmed-other", MonthFlowerPurchaseEligibilityRules.Evaluate(Enabled, Ready() with { LedgerStatus = state }).Reason);
    }
}
