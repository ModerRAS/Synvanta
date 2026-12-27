namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Inert local fields for one possible future recvTaskRwd call. The period key and attempt id are correlation data, not wire fields; this is not a send authorization or receipt.</summary>
public sealed record CyclicNoteRewardClaimRequest(long AttemptId, long BatchId, long TaskId, string PeriodKey);

public sealed record CyclicNoteRewardClaimPreparation(bool Ready, string Reason, CyclicNoteRewardClaimRequest? Request);

/// <summary>
/// Pure, read-only last eligibility view for materializing a claim request only from an actual InFlight entry.
/// Reuses the dispatch eligibility rules in a pure in-memory projection without that entry. It never sends,
/// transitions state, chooses another candidate, enters the activity, auto-completes or verifies a receipt.
/// </summary>
public static class CyclicNoteRewardClaimPreparationRules
{
    public static CyclicNoteRewardClaimPreparation Evaluate(
        CyclicNoteAttemptLedger? ledger, long attemptId, CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model, string? periodKey)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return No("cyclic-note-claim-request-attempt-state-invalid");
        var index = -1;
        for (var i = 0; i < ledger!.Entries.Length; i++)
            if (ledger.Entries[i].AttemptId == attemptId) { index = i; break; }
        if (index < 0) return No("cyclic-note-claim-request-attempt-not-found");
        var entry = ledger.Entries[index];
        if (entry.Phase != CyclicNoteAttemptPhase.InFlight) return No("cyclic-note-claim-request-attempt-not-inflight");
        var eligibility = CyclicNoteRewardDispatchRules.EvaluateStoredEligibility(ledger, index, entry, policy, model, periodKey);
        if (!eligibility.Ready) return No(eligibility.Reason);
        return new(true, "cyclic-note-claim-request-ready", new(entry.AttemptId, entry.Key.BatchId, entry.Key.TaskId, entry.Key.PeriodKey));
    }

    private static CyclicNoteRewardClaimPreparation No(string reason) => new(false, reason, null);
}
