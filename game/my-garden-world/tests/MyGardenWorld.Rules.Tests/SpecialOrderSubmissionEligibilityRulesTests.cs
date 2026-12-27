using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderSubmissionEligibilityRulesTests
{
    private static readonly SpecialOrderSubmissionPolicy On = new(true);
    private static SpecialOrderSubmissionEvidence Ready(SpecialOrderKind kind = SpecialOrderKind.Satin) => new(kind, true, PalaceOrderFact.Yes, PalaceOrderFact.Yes, PalaceOrderFact.No, 20, 20, false, true, true, false);

    [Fact]
    public void Default_is_off_and_only_known_nonvideo_canfinish_satin_or_decorate_orders_are_candidates()
    {
        Assert.False(new SpecialOrderSubmissionPolicy().Enabled); Assert.Equal(7, (int)SpecialOrderKind.Satin); Assert.Equal(8, (int)SpecialOrderKind.Decorate);
        Assert.Equal("special-order-policy-missing", SpecialOrderSubmissionEligibilityRules.Evaluate(null, Ready()).Reason); Assert.Equal("special-order-submission-disabled", SpecialOrderSubmissionEligibilityRules.Evaluate(new(), Ready()).Reason); Assert.Equal("special-order-evidence-missing", SpecialOrderSubmissionEligibilityRules.Evaluate(On, null).Reason);
        var satin = SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready()); Assert.True(satin.Eligible); Assert.Equal("special-order-submission-further-checks-candidate", satin.Reason); Assert.Equal(satin, SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready(SpecialOrderKind.Decorate)));
        Assert.Equal("special-order-kind-invalid", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready((SpecialOrderKind)9)).Reason); Assert.Equal("special-order-kind-invalid", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready((SpecialOrderKind)0)).Reason);
        Assert.Equal("special-order-sync-not-confirmed-fresh", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { ConfirmedFreshSync = false }).Reason);
        foreach (var fact in new[] { PalaceOrderFact.Unknown, PalaceOrderFact.No, (PalaceOrderFact)99 }) { Assert.Equal("special-order-fields-not-complete", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { FieldsComplete = fact }).Reason); Assert.Equal("special-order-cannot-finish-or-unknown", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { CanFinish = fact }).Reason); }
    }

    [Fact]
    public void Video_yes_or_unknown_is_never_handin_eligible_and_cannot_be_sent_through_flower_finish()
    {
        foreach (var fact in new[] { PalaceOrderFact.Yes, PalaceOrderFact.Unknown, (PalaceOrderFact)99 }) { var d = SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { IsVideo = fact }); Assert.False(d.Eligible); Assert.Equal("special-order-video-or-unknown-not-handin-eligible", d.Reason); }
        Assert.True(SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { IsVideo = PalaceOrderFact.No }).Eligible); Assert.Equal("special-order-cannot-finish-or-unknown", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { IsVideo = PalaceOrderFact.Unknown, CanFinish = PalaceOrderFact.No }).Reason);
    }

    [Fact]
    public void Explicit_quantity_inventory_freeze_board_guard_and_pending_must_all_allow_with_inventory_equal_or_more()
    {
        Assert.True(SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 21 }).Eligible); Assert.Equal("special-order-inventory-insufficient", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = 19 }).Reason);
        foreach (var bad in new long?[] { null, 0, -1 }) Assert.Equal("special-order-quantity-invalid", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { RequiredQuantity = bad }).Reason); foreach (var bad in new long?[] { null, -1 }) Assert.Equal("special-order-inventory-unknown-or-invalid", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { AvailableInventory = bad }).Reason);
        Assert.Equal("special-order-stock-rejection-freeze", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { StockRejectionFreezeActive = true }).Reason); Assert.Equal("special-order-shared-board-budget-blocks", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { SharedOrderBoardBudgetAllows = false }).Reason); Assert.Equal("special-order-session-or-experience-guard-blocks", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { SessionAndExperienceGuardAllows = false }).Reason); Assert.Equal("special-order-pending-blocks", SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready() with { PendingBlocks = true }).Reason);
        Assert.True(SpecialOrderSubmissionEligibilityRules.Evaluate(On, Ready(SpecialOrderKind.Decorate) with { RequiredQuantity = long.MaxValue, AvailableInventory = long.MaxValue }).Eligible);
    }
}
