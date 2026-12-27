using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public sealed record CyclicStoryOrderAdmissionDecision(
    bool Eligible,
    string Reason,
    ImmutableArray<CyclicStoryOrderCandidate> Candidates);

/// <summary>
/// Pure composition of default-off story candidate selection with the explicit attempt ledger snapshot.
/// Admission rejects a plan wholesale when any proposed target is already recorded or any attempt is unresolved.
/// It never reserves an attempt, verifies the period from a server, consumes resources, calls a RPC or sends.
/// </summary>
public static class CyclicStoryOrderAdmissionRules
{
    public static CyclicStoryOrderAdmissionDecision Evaluate(
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        CyclicStoryAttemptLedger? ledger,
        string? periodKey)
    {
        var selection = CyclicStoryOrderCandidateRules.Evaluate(policy, model);
        if (selection.Candidates.IsEmpty) return new(false, selection.Reason, ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        if (!CyclicStoryAttemptRules.IsValid(ledger)) return new(false, "cyclic-story-attempt-state-invalid", ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        if (string.IsNullOrWhiteSpace(periodKey)) return new(false, "cyclic-story-admission-period-invalid", ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        if (ledger!.Entries.Any(e => e.Phase is CyclicStoryAttemptPhase.Pending or CyclicStoryAttemptPhase.InFlight or CyclicStoryAttemptPhase.Unknown))
            return new(false, "cyclic-story-attempt-unresolved-blocks", ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        if (selection.Candidates.Any(c => ledger.Entries.Any(e => e.Key.BatchId == model!.BatchId && e.Key.PeriodKey == periodKey && e.Key.OrderIdx == c.OrderIdx)))
            return new(false, "cyclic-story-admission-target-already-recorded", ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        return new(true, "cyclic-story-admission-further-checks-candidates", selection.Candidates);
    }
}
