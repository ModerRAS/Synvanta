using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderHandinAdmissionFileStatus { Candidate = 0, Rejected = 1, AttemptStateUnavailable = 2 }

public sealed record SpecialOrderHandinAdmissionFileResult(
    SpecialOrderHandinAdmissionFileStatus Status,
    string Reason,
    SpecialOrderHandinAttemptLedger? Ledger);

/// <summary>
/// Read-only preflight: reads the persisted local attempt ledger through the scoped coordinator lease, then
/// applies the pure admission rules to caller-supplied facts. It does not reserve an attempt, write a ledger,
/// acquire stock, observe a receipt or send. Candidate is never authorization to dispatch.
/// </summary>
public sealed class SpecialOrderHandinAdmissionFilePreflight
{
    private readonly SpecialOrderHandinAttemptCoordinator _coordinator;

    public SpecialOrderHandinAdmissionFilePreflight(SpecialOrderHandinAttemptFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _coordinator = new SpecialOrderHandinAttemptCoordinator(store);
    }

    public SpecialOrderHandinAdmissionFileResult Evaluate(
        SpecialOrderSubmissionPolicy? policy,
        SpecialOrderSubmissionEvidence? evidence,
        SpecialOrderStockFreeze? freeze,
        SpecialOrderFingerprint? currentFingerprint,
        long? observedMissingInventory,
        SpecialOrderSharedBoardFacts? boardFacts)
    {
        var inspected = _coordinator.Inspect();
        if (inspected.Status != SpecialOrderHandinAttemptCoordinatorStatus.Observed || inspected.Ledger is null)
            return new(SpecialOrderHandinAdmissionFileStatus.AttemptStateUnavailable, inspected.Reason, null);
        var decision = SpecialOrderHandinAdmissionRules.Evaluate(policy, evidence, freeze, currentFingerprint, observedMissingInventory, boardFacts, inspected.Ledger);
        return new(decision.Eligible ? SpecialOrderHandinAdmissionFileStatus.Candidate : SpecialOrderHandinAdmissionFileStatus.Rejected, decision.Reason, inspected.Ledger);
    }
}
