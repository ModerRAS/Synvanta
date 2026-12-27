using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public sealed record CyclicNoteRewardDispatchDecision(bool Ready, string Reason);

/// <summary>
/// Pure pre-dispatch eligibility recheck for a persisted Pending note intent. The fresh default-off candidate
/// selection and admission run against the actual ledger without the pending entry itself, then the entry's own
/// batch/opaque period/target must still be present. Ready only permits an explicit local Pending-to-InFlight
/// transition; it never reserves, sends, enters, refreshes or asserts that a reward was granted.
/// </summary>
public static class CyclicNoteRewardDispatchRules
{
    public static CyclicNoteRewardDispatchDecision Evaluate(
        CyclicNoteAttemptLedger? ledger,
        long attemptId,
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        string? periodKey)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-dispatch-attempt-state-invalid");
        var index = -1;
        for (var i = 0; i < ledger!.Entries.Length; i++)
            if (ledger.Entries[i].AttemptId == attemptId) { index = i; break; }
        if (index < 0) return No("cyclic-note-dispatch-attempt-not-found");
        var entry = ledger.Entries[index];
        if (entry.Phase != CyclicNoteAttemptPhase.Pending) return No("cyclic-note-dispatch-attempt-not-pending");
        return EvaluateStoredEligibility(ledger, index, entry, policy, model, periodKey);
    }

    internal static CyclicNoteRewardDispatchDecision EvaluateStoredEligibility(
        CyclicNoteAttemptLedger ledger, int index, CyclicNoteAttemptEntry entry, CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model, string? periodKey)
    {
        var withoutPending = ledger with { Entries = ledger.Entries.RemoveAt(index) };
        var admission = CyclicNoteRewardAdmissionRules.Evaluate(policy, model, withoutPending, periodKey);
        if (!admission.Eligible) return new(false, admission.Reason);
        if (model!.BatchId!.Value != entry.Key.BatchId || !string.Equals(periodKey, entry.Key.PeriodKey, StringComparison.Ordinal))
            return No("cyclic-note-dispatch-target-mismatch");
        if (!admission.Candidates.Any(c => c.TaskId == entry.Key.TaskId))
            return No("cyclic-note-dispatch-target-not-claimable");
        return new(true, "cyclic-note-dispatch-still-eligible");
    }

    private static CyclicNoteRewardDispatchDecision No(string reason) => new(false, reason);
}
