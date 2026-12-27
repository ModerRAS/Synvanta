namespace MyGardenWorld.Rules.CyclicStory;

public sealed record CyclicNoteRewardEvidenceAssessment(bool Confirmed, string Reason);

/// <summary>
/// Pure association step between a structurally valid local evidence bundle and an actual stored attempt. The key
/// (including opaque period) must equal the entry, and only InFlight or Unknown entries can be evidence-confirmed.
/// It reuses the existing evidence thresholds, never decides a business rejection, sends, writes or changes state.
/// </summary>
public static class CyclicNoteRewardClaimEvidenceRules
{
    public static CyclicNoteRewardEvidenceAssessment Evaluate(
        CyclicNoteAttemptLedger? ledger,
        CyclicNoteRewardClaimEvidence? evidence)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-evidence-attempt-state-invalid");
        if (!CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid(evidence)) return No("cyclic-note-evidence-bundle-invalid");
        var entry = ledger!.Entries.FirstOrDefault(e => e.AttemptId == evidence!.AttemptId);
        if (entry is null) return No("cyclic-note-evidence-attempt-not-found");
        if (!Equals(entry.Key, evidence!.Key)) return No("cyclic-note-evidence-key-mismatch");
        var decision = entry.Phase switch
        {
            CyclicNoteAttemptPhase.InFlight => CyclicNoteRewardConfirmationRules.Evaluate(ledger, entry.AttemptId,
                evidence.Before, evidence.After, evidence.EvidenceIndependentOfClaim, evidence.AttributionExclusiveToThisAttempt),
            CyclicNoteAttemptPhase.Unknown => CyclicNoteRewardConfirmationRules.EvaluateUnknown(ledger, entry.AttemptId,
                evidence.Before, evidence.After, evidence.EvidenceIndependentOfClaim, evidence.AttributionExclusiveToThisAttempt),
            _ => null,
        };
        return decision is null ? No("cyclic-note-evidence-attempt-not-awaiting-confirmation") : new(decision.Confirmed, decision.Reason);
    }

    /// <summary>
    /// Explicit Unknown-only association. Requires the structurally valid bundle's full key to match an actual
    /// Unknown entry and reuses the unchanged unknown-evidence confirmation thresholds. It never touches or
    /// interprets InFlight, Pending or terminal entries as Unknown, writes or resolves anything by itself.
    /// </summary>
    public static CyclicNoteRewardEvidenceAssessment EvaluateUnknown(
        CyclicNoteAttemptLedger? ledger,
        CyclicNoteRewardClaimEvidence? evidence)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-evidence-attempt-state-invalid");
        if (!CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid(evidence)) return No("cyclic-note-evidence-bundle-invalid");
        var entry = ledger!.Entries.FirstOrDefault(e => e.AttemptId == evidence!.AttemptId);
        if (entry is null) return No("cyclic-note-evidence-attempt-not-found");
        if (!Equals(entry.Key, evidence!.Key)) return No("cyclic-note-evidence-key-mismatch");
        if (entry.Phase != CyclicNoteAttemptPhase.Unknown) return No("cyclic-note-evidence-attempt-not-unknown");
        var decision = CyclicNoteRewardConfirmationRules.EvaluateUnknown(ledger, entry.AttemptId,
            evidence.Before, evidence.After, evidence.EvidenceIndependentOfClaim, evidence.AttributionExclusiveToThisAttempt);
        return new(decision.Confirmed, decision.Reason);
    }

    /// <summary>
    /// Pure archival-recovery binding. Requires a structurally valid bundle for the actual same Confirmed entry
    /// and verifies that the unchanged InFlight evidence thresholds would be met, using an in-memory projection only.
    /// The actual ledger is never rewound, written, re-settled or validated for external authority.
    /// </summary>
    public static CyclicNoteRewardEvidenceAssessment EvaluateConfirmed(
        CyclicNoteAttemptLedger? ledger,
        CyclicNoteRewardClaimEvidence? evidence)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-evidence-attempt-state-invalid");
        if (!CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid(evidence)) return No("cyclic-note-evidence-bundle-invalid");
        var index = -1;
        for (var i = 0; i < ledger!.Entries.Length; i++)
            if (ledger.Entries[i].AttemptId == evidence!.AttemptId) { index = i; break; }
        if (index < 0) return No("cyclic-note-evidence-attempt-not-found");
        var entry = ledger.Entries[index];
        if (!Equals(entry.Key, evidence!.Key)) return No("cyclic-note-evidence-key-mismatch");
        if (entry.Phase != CyclicNoteAttemptPhase.Confirmed) return No("cyclic-note-evidence-attempt-not-confirmed");
        var projected = ledger with { Entries = ledger.Entries.SetItem(index, entry with { Phase = CyclicNoteAttemptPhase.InFlight }) };
        var decision = CyclicNoteRewardConfirmationRules.Evaluate(projected, entry.AttemptId,
            evidence.Before, evidence.After, evidence.EvidenceIndependentOfClaim, evidence.AttributionExclusiveToThisAttempt);
        return new(decision.Confirmed, decision.Reason);
    }

    private static CyclicNoteRewardEvidenceAssessment No(string reason) => new(false, reason);
}
