using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardAdmissionFileStatus { Candidate = 0, Rejected = 1, AttemptStateUnavailable = 2 }

public sealed record CyclicNoteRewardAdmissionFileResult(
    CyclicNoteRewardAdmissionFileStatus Status,
    string Reason,
    CyclicNoteAttemptLedger? ObservedLedger,
    ImmutableArray<CyclicNoteRewardCandidate> Candidates);

/// <summary>
/// Read-only preflight for future note reward claims. Disabled policies and selection failures do not touch storage.
/// Once there are candidates, Inspect reads an actual ledger under a cooperative lease and pure admission is evaluated
/// against that snapshot. It never reserves, writes, enters the activity, refreshes or sends recvTaskRwd.
/// </summary>
public sealed class CyclicNoteRewardAdmissionFilePreflight
{
    private readonly CyclicNoteAttemptCoordinator _coordinator;

    public CyclicNoteRewardAdmissionFilePreflight(CyclicNoteAttemptFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _coordinator = new CyclicNoteAttemptCoordinator(store);
    }

    public CyclicNoteRewardAdmissionFileResult Evaluate(CyclicNoteRewardPolicy? policy, CyclicNoteRewardReadModel? model, string? periodKey)
    {
        var selection = CyclicNoteRewardCandidateRules.Evaluate(policy, model);
        if (!selection.Eligible) return Rejected(selection.Reason, null);
        var inspected = _coordinator.Inspect();
        if (inspected.Status != CyclicNoteAttemptCoordinatorStatus.Observed || inspected.Ledger is null)
            return new(CyclicNoteRewardAdmissionFileStatus.AttemptStateUnavailable, inspected.Reason, null, ImmutableArray<CyclicNoteRewardCandidate>.Empty);
        var admission = CyclicNoteRewardAdmissionRules.Evaluate(policy, model, inspected.Ledger, periodKey);
        if (!admission.Eligible) return Rejected(admission.Reason, inspected.Ledger);
        return new(CyclicNoteRewardAdmissionFileStatus.Candidate, admission.Reason, inspected.Ledger, admission.Candidates);
    }

    private static CyclicNoteRewardAdmissionFileResult Rejected(string reason, CyclicNoteAttemptLedger? ledger) =>
        new(CyclicNoteRewardAdmissionFileStatus.Rejected, reason, ledger, ImmutableArray<CyclicNoteRewardCandidate>.Empty);
}
