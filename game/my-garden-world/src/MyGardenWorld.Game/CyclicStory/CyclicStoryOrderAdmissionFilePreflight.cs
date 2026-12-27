using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryOrderAdmissionFileStatus { Candidate = 0, Rejected = 1, AttemptStateUnavailable = 2 }

public sealed record CyclicStoryOrderAdmissionFileResult(
    CyclicStoryOrderAdmissionFileStatus Status,
    string Reason,
    CyclicStoryAttemptLedger? ObservedLedger,
    ImmutableArray<CyclicStoryOrderCandidate> Candidates);

/// <summary>
/// Read-only preflight: pure default-off selection failures return without touching the store. Once selection has
/// candidates, reads the actual persisted ledger under the coordinator's cooperative lease and runs the pure
/// admission with that snapshot. It never reserves an attempt, writes a ledger, scans the ending period or sends.
/// </summary>
public sealed class CyclicStoryOrderAdmissionFilePreflight
{
    private readonly CyclicStoryAttemptCoordinator _coordinator;

    public CyclicStoryOrderAdmissionFilePreflight(CyclicStoryAttemptFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _coordinator = new CyclicStoryAttemptCoordinator(store);
    }

    public CyclicStoryOrderAdmissionFileResult Evaluate(CyclicStoryOrderPolicy? policy, CyclicStoryOrderReadModel? model, string? periodKey)
    {
        var selection = CyclicStoryOrderCandidateRules.Evaluate(policy, model);
        if (selection.Candidates.IsEmpty) return Rejected(selection.Reason, null);
        var inspected = _coordinator.Inspect();
        if (inspected.Status != CyclicStoryAttemptCoordinatorStatus.Observed || inspected.Ledger is null)
            return new(CyclicStoryOrderAdmissionFileStatus.AttemptStateUnavailable, inspected.Reason, null, ImmutableArray<CyclicStoryOrderCandidate>.Empty);
        var admission = CyclicStoryOrderAdmissionRules.Evaluate(policy, model, inspected.Ledger, periodKey);
        if (!admission.Eligible) return Rejected(admission.Reason, inspected.Ledger);
        return new(CyclicStoryOrderAdmissionFileStatus.Candidate, admission.Reason, inspected.Ledger, admission.Candidates);
    }

    private static CyclicStoryOrderAdmissionFileResult Rejected(string reason, CyclicStoryAttemptLedger? ledger) =>
        new(CyclicStoryOrderAdmissionFileStatus.Rejected, reason, ledger, ImmutableArray<CyclicStoryOrderCandidate>.Empty);
}
