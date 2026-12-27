namespace MyGardenWorld.Rules.PalaceOrders;

public enum PalaceOrderFact { Unknown = 0, No = 1, Yes = 2 }

public sealed record PalaceOrderSubmissionPolicy(bool Enabled = false, bool RequireDoubleGoldWindow = false);

public sealed record PalaceOrderSubmissionEvidence(
    bool AuthoritativeAfterEnterRefresh,
    long? OrderId,
    PalaceOrderFact OrderFieldsComplete,
    long? RequiredQuantity,
    long? AvailableInventory,
    PalaceOrderFact DailyAllowanceAuthoritative,
    long? RemainingDailyCompletions,
    PalaceOrderFact DoubleGoldActive,
    long? DoubleGoldRemainingMs,
    bool PendingOrConflictBlocks);

public sealed record PalaceOrderSubmissionDecision(bool Eligible, string Reason);

/// <summary>
/// Pure default-off candidate gate for a palace order submission. It reads no order state or inventory, reserves
/// nothing and does not claim the required same-version atomic settlement or send gs.orderPalace.finishOrder.
/// </summary>
public static class PalaceOrderSubmissionEligibilityRules
{
    public const long MinimumDoubleGoldRemainingMs = 60_000;

    public static PalaceOrderSubmissionDecision Evaluate(PalaceOrderSubmissionPolicy? policy, PalaceOrderSubmissionEvidence? evidence)
    {
        if (policy is null) return No("palace-order-policy-missing");
        if (!policy.Enabled) return No("palace-order-submission-disabled");
        if (evidence is null) return No("palace-order-evidence-missing");
        if (!evidence.AuthoritativeAfterEnterRefresh) return No("palace-order-not-authorized-by-enter-refresh");
        if (evidence.OrderFieldsComplete != PalaceOrderFact.Yes) return No("palace-order-fields-not-complete");
        if (evidence.OrderId is not > 0) return No("palace-order-id-invalid");
        if (evidence.RequiredQuantity is not > 0) return No("palace-order-quantity-invalid");
        if (evidence.AvailableInventory is not >= 0) return No("palace-order-inventory-unknown-or-invalid");
        if (evidence.DailyAllowanceAuthoritative != PalaceOrderFact.Yes) return No("palace-order-daily-allowance-unknown");
        if (evidence.RemainingDailyCompletions is not >= 0) return No("palace-order-daily-remaining-unknown-or-invalid");
        if (evidence.RemainingDailyCompletions < 1) return No("palace-order-daily-limit");
        if (evidence.PendingOrConflictBlocks) return No("palace-order-pending-or-conflict-blocks");
        if (policy.RequireDoubleGoldWindow)
        {
            if (evidence.DoubleGoldActive != PalaceOrderFact.Yes) return No("palace-order-double-gold-not-explicitly-active");
            if (evidence.DoubleGoldRemainingMs is not >= 0) return No("palace-order-double-gold-remaining-unknown-or-invalid");
            if (evidence.DoubleGoldRemainingMs < MinimumDoubleGoldRemainingMs) return No("palace-order-double-gold-window-too-short");
        }
        if (evidence.AvailableInventory < evidence.RequiredQuantity) return No("palace-order-inventory-insufficient");
        return new(true, "palace-order-submission-further-checks-candidate");
    }

    private static PalaceOrderSubmissionDecision No(string reason) => new(false, reason);
}
