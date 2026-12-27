namespace MyGardenWorld.Rules.SpecialOrders;

public enum SpecialOrderKind { Satin = 7, Decorate = 8 }

public sealed record SpecialOrderSubmissionPolicy(bool Enabled = false);

public sealed record SpecialOrderSubmissionEvidence(
    SpecialOrderKind Kind,
    bool ConfirmedFreshSync,
    PalaceOrders.PalaceOrderFact FieldsComplete,
    PalaceOrders.PalaceOrderFact CanFinish,
    PalaceOrders.PalaceOrderFact IsVideo,
    long? RequiredQuantity,
    long? AvailableInventory,
    bool StockRejectionFreezeActive,
    bool SharedOrderBoardBudgetAllows,
    bool SessionAndExperienceGuardAllows,
    bool PendingBlocks);

public sealed record SpecialOrderSubmissionDecision(bool Eligible, string Reason);

/// <summary>
/// Pure default-off candidate gate for non-video satin (7) or decorate (8) flower hand-in orders. It never plans
/// video rewards, calls share/SDK, freezes stock, mutates order counts or sends gs.orderFlower.finish*.
/// </summary>
public static class SpecialOrderSubmissionEligibilityRules
{
    public static SpecialOrderSubmissionDecision Evaluate(SpecialOrderSubmissionPolicy? policy, SpecialOrderSubmissionEvidence? evidence)
    {
        if (policy is null) return No("special-order-policy-missing");
        if (!policy.Enabled) return No("special-order-submission-disabled");
        if (evidence is null) return No("special-order-evidence-missing");
        if (evidence.Kind is not (SpecialOrderKind.Satin or SpecialOrderKind.Decorate)) return No("special-order-kind-invalid");
        if (!evidence.ConfirmedFreshSync) return No("special-order-sync-not-confirmed-fresh");
        if (evidence.FieldsComplete != PalaceOrders.PalaceOrderFact.Yes) return No("special-order-fields-not-complete");
        if (evidence.CanFinish != PalaceOrders.PalaceOrderFact.Yes) return No("special-order-cannot-finish-or-unknown");
        if (evidence.IsVideo != PalaceOrders.PalaceOrderFact.No) return No("special-order-video-or-unknown-not-handin-eligible");
        if (evidence.RequiredQuantity is not > 0) return No("special-order-quantity-invalid");
        if (evidence.AvailableInventory is not >= 0) return No("special-order-inventory-unknown-or-invalid");
        if (evidence.AvailableInventory < evidence.RequiredQuantity) return No("special-order-inventory-insufficient");
        if (evidence.StockRejectionFreezeActive) return No("special-order-stock-rejection-freeze");
        if (!evidence.SharedOrderBoardBudgetAllows) return No("special-order-shared-board-budget-blocks");
        if (!evidence.SessionAndExperienceGuardAllows) return No("special-order-session-or-experience-guard-blocks");
        if (evidence.PendingBlocks) return No("special-order-pending-blocks");
        return new(true, "special-order-submission-further-checks-candidate");
    }

    private static SpecialOrderSubmissionDecision No(string reason) => new(false, reason);
}
