using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public sealed record CyclicNoteRewardAdmissionDecision(
    bool Eligible,
    string Reason,
    ImmutableArray<CyclicNoteRewardCandidate> Candidates);

/// <summary>
/// Pure composition of default-off note reward candidate filtering with an explicit note-attempt ledger snapshot.
/// It never calls enter/recvTaskRwd, performs natural completion, reserves an attempt, verifies a server period
/// or sends. Any proposed target already recorded in a non-Abandoned terminal state, or any unresolved attempt,
/// rejects the whole plan. An explicitly Abandoned target is permanently excluded from this plan and is never retried.
/// </summary>
public static class CyclicNoteRewardAdmissionRules
{
    public static CyclicNoteRewardAdmissionDecision Evaluate(
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        CyclicNoteAttemptLedger? ledger,
        string? periodKey)
    {
        var selection = CyclicNoteRewardCandidateRules.Evaluate(policy, model);
        if (!selection.Eligible) return new(false, selection.Reason, ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return new(false, "cyclic-note-attempt-state-invalid", ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        if (string.IsNullOrWhiteSpace(periodKey)) return new(false, "cyclic-note-admission-period-invalid", ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        if (ledger!.Entries.Any(e => e.Phase is CyclicNoteAttemptPhase.Pending or CyclicNoteAttemptPhase.InFlight or CyclicNoteAttemptPhase.Unknown))
            return new(false, "cyclic-note-attempt-unresolved-blocks", ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        if (selection.Candidates.Any(c => ledger.Entries.Any(e => e.Phase != CyclicNoteAttemptPhase.Abandoned && e.Key.BatchId == model!.BatchId && e.Key.PeriodKey == periodKey && e.Key.TaskId == c.TaskId)))
            return new(false, "cyclic-note-admission-target-already-recorded", ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        var candidates = selection.Candidates.Where(c => !ledger.Entries.Any(e => e.Phase == CyclicNoteAttemptPhase.Abandoned && e.Key.BatchId == model!.BatchId && e.Key.PeriodKey == periodKey && e.Key.TaskId == c.TaskId)).ToImmutableArray();
        if (candidates.IsEmpty) return new(false, "cyclic-note-admission-no-unattempted-candidate", ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        return new(true, "cyclic-note-admission-further-checks-candidates", candidates);
    }
}
