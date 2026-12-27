namespace MyGardenWorld.Rules.SpecialOrders;

public sealed record SpecialOrderHandinPrecheckDecision(bool Eligible, string Reason);

/// <summary>
/// Pure composition of the default-off non-video hand-in eligibility, the explicit stock-freeze value and
/// the shared-board budget snapshot. A candidate still requires durable reservation, real evidence and a gated sender.
/// This does not parse responses, persist state, reserve inventory, or perform video reward actions.
/// </summary>
public static class SpecialOrderHandinPrecheckRules
{
    public static SpecialOrderHandinPrecheckDecision Evaluate(
        SpecialOrderSubmissionPolicy? policy,
        SpecialOrderSubmissionEvidence? evidence,
        SpecialOrderStockFreeze? freeze,
        SpecialOrderFingerprint? currentFingerprint,
        long? observedMissingInventory,
        SpecialOrderSharedBoardFacts? boardFacts)
    {
        var eligibility = SpecialOrderSubmissionEligibilityRules.Evaluate(policy, evidence);
        if (!eligibility.Eligible) return new(false, eligibility.Reason);

        var stock = SpecialOrderStockFreezeRules.EvaluateFreeze(freeze, currentFingerprint, observedMissingInventory);
        if (stock.FreezeActive) return new(false, stock.Reason);

        var board = SpecialOrderSharedBoardRules.Evaluate(boardFacts);
        var (allowed, reason) = evidence!.Kind == SpecialOrderKind.Satin
            ? (board.SatinCandidateAllowed, board.SatinReason)
            : (board.DecorateCandidateAllowed, board.DecorateReason);
        if (!allowed) return new(false, reason);

        return new(true, "special-order-handin-precheck-further-checks-candidate");
    }
}
