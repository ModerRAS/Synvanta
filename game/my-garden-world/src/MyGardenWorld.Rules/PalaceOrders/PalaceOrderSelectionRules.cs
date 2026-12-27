namespace MyGardenWorld.Rules.PalaceOrders;

public sealed record PalaceOrderSelectionCandidate(
    long OrderId,
    string? SourceKey,
    long RequiredQuantity,
    PalaceOrderFact FieldsComplete,
    PalaceOrderFact Completed,
    PalaceOrderFact DailyCompletable);

public enum PalaceOrderSelectionStatus { Selected = 0, NoneEligible = 1, Unknown = 2 }

public sealed record PalaceOrderSelectionDecision(PalaceOrderSelectionStatus Status, string Reason, PalaceOrderSelectionCandidate? Selected);

/// <summary>
/// Deterministic read-only selection: validate the entire explicit candidate list, reject duplicate IDs or unknown
/// facts, ignore completed/non-daily entries, and pick the smallest eligible OrderId. This is not the old first-array
/// entry rule and it reads no sync or palace order storage and never submits or reserves inventory.
/// </summary>
public static class PalaceOrderSelectionRules
{
    public static PalaceOrderSelectionDecision SelectForDailyCompletion(IReadOnlyList<PalaceOrderSelectionCandidate?>? candidates)
    {
        if (candidates is null) return Unknown("palace-order-selection-candidates-missing");
        var ids = new HashSet<long>();
        foreach (var candidate in candidates)
        {
            if (candidate is null || candidate.OrderId <= 0 || candidate.RequiredQuantity <= 0 || string.IsNullOrWhiteSpace(candidate.SourceKey)) return Unknown("palace-order-selection-candidate-invalid");
            if (!ids.Add(candidate.OrderId)) return Unknown("palace-order-selection-duplicate-order-id");
            if (candidate.FieldsComplete == PalaceOrderFact.Unknown) return Unknown("palace-order-selection-fields-unknown");
            if (candidate.FieldsComplete == PalaceOrderFact.No) return Unknown("palace-order-selection-fields-incomplete");
            if (candidate.Completed == PalaceOrderFact.Unknown) return Unknown("palace-order-selection-completed-unknown");
            if (candidate.DailyCompletable == PalaceOrderFact.Unknown) return Unknown("palace-order-selection-daily-unknown");
            if (candidate.FieldsComplete != PalaceOrderFact.Yes || candidate.Completed is not (PalaceOrderFact.Yes or PalaceOrderFact.No) || candidate.DailyCompletable is not (PalaceOrderFact.Yes or PalaceOrderFact.No)) return Unknown("palace-order-selection-candidate-invalid");
        }
        var selected = candidates.Where(x => x!.Completed == PalaceOrderFact.No && x.DailyCompletable == PalaceOrderFact.Yes).OrderBy(x => x!.OrderId).ThenBy(x => x!.OrderId).FirstOrDefault();
        return selected is null ? new(PalaceOrderSelectionStatus.NoneEligible, "palace-order-selection-none-daily-eligible", null) : new(PalaceOrderSelectionStatus.Selected, "palace-order-selection-smallest-daily-order-id", selected);
    }

    private static PalaceOrderSelectionDecision Unknown(string reason) => new(PalaceOrderSelectionStatus.Unknown, reason, null);
}
