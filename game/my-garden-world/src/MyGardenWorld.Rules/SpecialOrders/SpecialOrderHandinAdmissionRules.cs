namespace MyGardenWorld.Rules.SpecialOrders;

public sealed record SpecialOrderHandinAdmissionDecision(bool Eligible, string Reason);

/// <summary>
/// Pure admission composite adding the separate durable-attempt state to the existing non-video precheck.
/// It neither reserves an attempt nor sends, and green is only a candidate for an explicit Reserve operation.
/// </summary>
public static class SpecialOrderHandinAdmissionRules
{
    public static SpecialOrderHandinAdmissionDecision Evaluate(
        SpecialOrderSubmissionPolicy? policy,
        SpecialOrderSubmissionEvidence? evidence,
        SpecialOrderStockFreeze? freeze,
        SpecialOrderFingerprint? currentFingerprint,
        long? observedMissingInventory,
        SpecialOrderSharedBoardFacts? boardFacts,
        SpecialOrderHandinAttemptLedger? ledger)
    {
        var precheck = SpecialOrderHandinPrecheckRules.Evaluate(policy, evidence, freeze, currentFingerprint, observedMissingInventory, boardFacts);
        if (!precheck.Eligible) return new(false, precheck.Reason);
        if (!SpecialOrderHandinAttemptRules.IsValid(ledger)) return new(false, "special-handin-attempt-state-invalid");
        if (!SpecialOrderStockFreezeRules.IsValidFingerprint(currentFingerprint)) return new(false, "special-handin-admission-fingerprint-invalid");
        if (ledger!.Entries.Any(e => e.Kind == evidence!.Kind && SpecialOrderStockFreezeRules.Matches(e.Fingerprint, currentFingerprint)))
            return new(false, "special-handin-attempt-order-already-recorded");
        if (ledger.Entries.Any(e => e.Phase is SpecialOrderHandinAttemptPhase.Pending or SpecialOrderHandinAttemptPhase.InFlight or SpecialOrderHandinAttemptPhase.Unknown))
            return new(false, "special-handin-attempt-unresolved-blocks");
        return new(true, "special-handin-admission-further-checks-candidate");
    }
}
