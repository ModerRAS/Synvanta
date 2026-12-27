using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public sealed record CyclicNoteRewardConfirmationDecision(bool Confirmed, string Reason);

/// <summary>
/// Pure confirmation filter for a dispatched, unresolved local note claim intent (InFlight or Unknown). A positive result requires two
/// trustworthy snapshots for the same batch, a claimable target before, and authoritative Completed=Yes plus
/// AlreadyClaimed No-to-Yes after. Independent read-only evidence and exclusivity of attribution are explicit
/// caller attestations. Failure to confirm is not evidence of business rejection, and no outcome or RPC is sent.
/// </summary>
public static class CyclicNoteRewardConfirmationRules
{
    public static CyclicNoteRewardConfirmationDecision Evaluate(
        CyclicNoteAttemptLedger? ledger,
        long attemptId,
        CyclicNoteRewardReadModel? before,
        CyclicNoteRewardReadModel? after,
        bool evidenceIndependentOfClaim,
        bool attributionExclusiveToThisAttempt)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-confirmation-attempt-state-invalid");
        var entry = ledger!.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return No("cyclic-note-confirmation-attempt-not-found");
        if (entry.Phase != CyclicNoteAttemptPhase.InFlight) return No("cyclic-note-confirmation-attempt-not-inflight");
        return EvaluateEvidence(entry, before, after, evidenceIndependentOfClaim, attributionExclusiveToThisAttempt);
    }

    /// <summary>Evaluates explicit evidence only for an actual Unknown attempt; never applies to InFlight, Pending or a terminal entry.</summary>
    public static CyclicNoteRewardConfirmationDecision EvaluateUnknown(
        CyclicNoteAttemptLedger? ledger,
        long attemptId,
        CyclicNoteRewardReadModel? before,
        CyclicNoteRewardReadModel? after,
        bool evidenceIndependentOfClaim,
        bool attributionExclusiveToThisAttempt)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-confirmation-attempt-state-invalid");
        var entry = ledger!.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return No("cyclic-note-confirmation-attempt-not-found");
        if (entry.Phase != CyclicNoteAttemptPhase.Unknown) return No("cyclic-note-confirmation-attempt-not-unknown");
        return EvaluateEvidence(entry, before, after, evidenceIndependentOfClaim, attributionExclusiveToThisAttempt);
    }

    private static CyclicNoteRewardConfirmationDecision EvaluateEvidence(
        CyclicNoteAttemptEntry entry,
        CyclicNoteRewardReadModel? before,
        CyclicNoteRewardReadModel? after,
        bool evidenceIndependentOfClaim,
        bool attributionExclusiveToThisAttempt)
    {
        if (!evidenceIndependentOfClaim) return No("cyclic-note-confirmation-evidence-not-independent");
        if (!attributionExclusiveToThisAttempt) return No("cyclic-note-confirmation-attribution-unproven");
        if (!IsTrustedSnapshot(before) || !IsTrustedSnapshot(after)) return No("cyclic-note-confirmation-snapshot-not-trusted");
        if (before!.BatchId != entry.Key.BatchId || after!.BatchId != entry.Key.BatchId)
            return No("cyclic-note-confirmation-batch-mismatch");
        var prior = before.Slots.FirstOrDefault(s => s.TaskId == entry.Key.TaskId);
        var current = after.Slots.FirstOrDefault(s => s.TaskId == entry.Key.TaskId);
        if (prior is null || current is null) return No("cyclic-note-confirmation-target-missing");
        if (prior.Completed != CyclicNoteFact.Yes || prior.RecvMapClaimable != CyclicNoteFact.Yes || prior.AlreadyClaimed != CyclicNoteFact.No)
            return No("cyclic-note-confirmation-baseline-not-claimable");
        if (current.Completed != CyclicNoteFact.Yes) return No("cyclic-note-confirmation-completion-unconfirmed");
        if (current.AlreadyClaimed != CyclicNoteFact.Yes) return No("cyclic-note-confirmation-claimed-state-unconfirmed");
        return new(true, "cyclic-note-confirmation-evidence-observed");
    }

    private static bool IsTrustedSnapshot(CyclicNoteRewardReadModel? model)
    {
        if (model is null || !model.ActivityExists || model.ActivityType != CyclicNoteRewardCandidateRules.ActivityType
            || model.Phase != CyclicNoteRewardCandidateRules.ActivePhase || model.BatchId is not > 0
            || !model.ServerTimeTrusted || !model.AuthoritativeSnapshotConfirmed || !model.NoNaturalProgressionOrOtherWritesConfirmed || !model.RecvMapReadable) return false;
        if (model.Slots.IsDefault || model.Slots.Length != CyclicNoteRewardCandidateRules.MaxTaskSlots) return false;
        var seen = new HashSet<long>();
        foreach (var slot in model.Slots)
        {
            if (slot is null || slot.TaskId <= 0 || !seen.Add(slot.TaskId) || !Enum.IsDefined(slot.Completed)
                || !Enum.IsDefined(slot.RecvMapClaimable) || !Enum.IsDefined(slot.AlreadyClaimed)) return false;
        }
        return true;
    }

    private static CyclicNoteRewardConfirmationDecision No(string reason) => new(false, reason);
}
