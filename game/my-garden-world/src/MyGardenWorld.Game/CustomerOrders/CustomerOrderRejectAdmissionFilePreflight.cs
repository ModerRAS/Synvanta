using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

public enum CustomerOrderRejectAdmissionFileStatus { Candidate = 0, Rejected = 1, CooldownStateUnavailable = 2 }

public sealed record CustomerOrderRejectAdmissionFileResult(
    CustomerOrderRejectAdmissionFileStatus Status,
    string Reason,
    CustomerOrderRejectCooldownSnapshot? ObservedSnapshot);

/// <summary>
/// Read-only preflight for a future auto-reject candidate. Disabled/unconfirmed policy is rejected before any
/// file access. Once enabled, reads the real explicit cooldown snapshot under the coordinator's cooperative lease
/// and overrides any caller-provided Cooldowns with that observed snapshot. Other safety facts remain explicit
/// caller assertions. It does not probe writability, but it does reject an existing obviously read-only data file
/// after pure admission. It never rejects orders, records failure, writes state or sends.
/// </summary>
public sealed class CustomerOrderRejectAdmissionFilePreflight
{
    private readonly CustomerOrderRejectCooldownCoordinator _coordinator;
    private readonly CustomerOrderRejectCooldownFileStore _store;

    public CustomerOrderRejectAdmissionFilePreflight(CustomerOrderRejectCooldownFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _coordinator = new CustomerOrderRejectCooldownCoordinator(store);
    }

    public CustomerOrderRejectAdmissionFileResult Evaluate(CustomerOrderRejectPolicy? policy, CustomerOrderRejectEvidence? evidence)
    {
        if (policy is null || !policy.AutoRejectEnabled || !policy.UserExplicitlyConfirmedIrreversibleReject || evidence is null)
        {
            var early = CustomerOrderRejectAdmissionRules.Evaluate(policy, evidence);
            return new(CustomerOrderRejectAdmissionFileStatus.Rejected, early.Reason, null);
        }
        var inspected = _coordinator.Inspect(evidence.NpcId, evidence.NowUnixMs);
        if (inspected.Status != CustomerOrderRejectCooldownCoordinatorStatus.Inspected || inspected.Snapshot is null)
            return new(CustomerOrderRejectAdmissionFileStatus.CooldownStateUnavailable, inspected.Reason, null);
        var actualEvidence = evidence with { Cooldowns = inspected.Snapshot };
        var decision = CustomerOrderRejectAdmissionRules.Evaluate(policy, actualEvidence);
        if (!decision.Eligible) return new(CustomerOrderRejectAdmissionFileStatus.Rejected, decision.Reason, inspected.Snapshot);
        try
        {
            if (File.Exists(_store.FullPath) && (File.GetAttributes(_store.FullPath) & FileAttributes.ReadOnly) != 0)
                return new(CustomerOrderRejectAdmissionFileStatus.Rejected, "customer-order-reject-cooldown-file-readonly", inspected.Snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new(CustomerOrderRejectAdmissionFileStatus.CooldownStateUnavailable, "customer-order-reject-cooldown-file-attributes-unavailable", inspected.Snapshot); }
        return new(CustomerOrderRejectAdmissionFileStatus.Candidate, decision.Reason, inspected.Snapshot);
    }
}
