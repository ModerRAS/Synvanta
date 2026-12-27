using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class PalaceOrderSubmissionEligibilityRulesTests
{
    private static PalaceOrderSubmissionEvidence Ready() => new(true, 801, PalaceOrderFact.Yes, 20, 21, PalaceOrderFact.Yes, 1, PalaceOrderFact.Unknown, null, false);
    private static readonly PalaceOrderSubmissionPolicy On = new(true); private static readonly PalaceOrderSubmissionPolicy GoldOn = new(true, true);

    [Fact]
    public void Default_is_off_and_authoritative_complete_order_fields_inventory_and_positive_quantities_are_required()
    {
        Assert.False(new PalaceOrderSubmissionPolicy().Enabled); Assert.False(new PalaceOrderSubmissionPolicy().RequireDoubleGoldWindow); Assert.Equal(60_000, PalaceOrderSubmissionEligibilityRules.MinimumDoubleGoldRemainingMs);
        Assert.Equal("palace-order-policy-missing", PalaceOrderSubmissionEligibilityRules.Evaluate(null, Ready()).Reason); Assert.Equal("palace-order-submission-disabled", PalaceOrderSubmissionEligibilityRules.Evaluate(new(), Ready()).Reason); Assert.Equal("palace-order-evidence-missing", PalaceOrderSubmissionEligibilityRules.Evaluate(On, null).Reason);
        var ok = PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready()); Assert.True(ok.Eligible); Assert.Equal("palace-order-submission-further-checks-candidate", ok.Reason); Assert.True(PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 20 }).Eligible);
        Assert.Equal("palace-order-not-authorized-by-enter-refresh", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AuthoritativeAfterEnterRefresh = false }).Reason);
        foreach (var fact in new[] { PalaceOrderFact.Unknown, PalaceOrderFact.No, (PalaceOrderFact)99 }) Assert.Equal("palace-order-fields-not-complete", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { OrderFieldsComplete = fact }).Reason);
        foreach (var bad in new long?[] { null, 0, -1 }) { Assert.Equal("palace-order-id-invalid", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { OrderId = bad }).Reason); Assert.Equal("palace-order-quantity-invalid", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RequiredQuantity = bad }).Reason); }
        foreach (var bad in new long?[] { null, -1 }) Assert.Equal("palace-order-inventory-unknown-or-invalid", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = bad }).Reason); Assert.Equal("palace-order-inventory-insufficient", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 19 }).Reason); Assert.Equal("palace-order-inventory-insufficient", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 0 }).Reason);
        Assert.Equal("palace-order-pending-or-conflict-blocks", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { PendingOrConflictBlocks = true }).Reason);
    }

    [Fact]
    public void Daily_remaining_must_be_explicit_authoritative_nonnegative_and_positive_without_local_inference()
    {
        foreach (var fact in new[] { PalaceOrderFact.Unknown, PalaceOrderFact.No, (PalaceOrderFact)99 }) Assert.Equal("palace-order-daily-allowance-unknown", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { DailyAllowanceAuthoritative = fact }).Reason);
        foreach (var remaining in new long?[] { null, -1 }) Assert.Equal("palace-order-daily-remaining-unknown-or-invalid", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RemainingDailyCompletions = remaining }).Reason);
        Assert.Equal("palace-order-daily-limit", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RemainingDailyCompletions = 0 }).Reason); Assert.True(PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RemainingDailyCompletions = 1 }).Eligible); Assert.True(PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RemainingDailyCompletions = long.MaxValue }).Eligible);
        Assert.Equal("palace-order-daily-limit", PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 1000, RemainingDailyCompletions = 0 }).Reason);
    }

    [Fact]
    public void Double_gold_window_only_applies_when_explicitly_required_and_needs_active_with_sixty_seconds_remaining()
    {
        Assert.True(PalaceOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { DoubleGoldActive = PalaceOrderFact.No, DoubleGoldRemainingMs = -1 }).Eligible);
        var ok = PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = PalaceOrderFact.Yes, DoubleGoldRemainingMs = 60_000 }); Assert.True(ok.Eligible); Assert.True(PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = PalaceOrderFact.Yes, DoubleGoldRemainingMs = 60_001 }).Eligible);
        foreach (var fact in new[] { PalaceOrderFact.Unknown, PalaceOrderFact.No, (PalaceOrderFact)99 }) Assert.Equal("palace-order-double-gold-not-explicitly-active", PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = fact, DoubleGoldRemainingMs = 120_000 }).Reason);
        foreach (var remaining in new long?[] { null, -1 }) Assert.Equal("palace-order-double-gold-remaining-unknown-or-invalid", PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = PalaceOrderFact.Yes, DoubleGoldRemainingMs = remaining }).Reason);
        Assert.Equal("palace-order-double-gold-window-too-short", PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = PalaceOrderFact.Yes, DoubleGoldRemainingMs = 59_999 }).Reason); Assert.Equal("palace-order-double-gold-window-too-short", PalaceOrderSubmissionEligibilityRules.Evaluate(GoldOn, Ready() with { DoubleGoldActive = PalaceOrderFact.Yes, DoubleGoldRemainingMs = 0 }).Reason);
    }
}
