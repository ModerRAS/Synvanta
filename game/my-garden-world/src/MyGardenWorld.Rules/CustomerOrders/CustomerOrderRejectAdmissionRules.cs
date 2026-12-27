namespace MyGardenWorld.Rules.CustomerOrders;

public sealed record CustomerOrderRejectPolicy(
    bool AutoRejectEnabled = false,
    bool UserExplicitlyConfirmedIrreversibleReject = false);

public sealed record CustomerOrderRejectEvidence(
    long NpcId,
    long NowUnixMs,
    CustomerOrderTriState CanSafelyRejectConfirmed,
    bool PendingOrUncertainAttemptBlocks,
    bool SessionAndGuardAllow,
    bool CooldownLedgerWritableConfirmed,
    CustomerOrderRejectCooldownSnapshot? Cooldowns);

public sealed record CustomerOrderRejectAdmissionDecision(bool Eligible, string Reason);

/// <summary>
/// Pure default-off admission for a future auto-reject candidate. All safety facts are explicit caller inputs;
/// this never classifies an order, decides rejection, records failure, writes a ledger, calls rejectOrder or sends.
/// </summary>
public static class CustomerOrderRejectAdmissionRules
{
    public static CustomerOrderRejectAdmissionDecision Evaluate(CustomerOrderRejectPolicy? policy, CustomerOrderRejectEvidence? evidence)
    {
        if (policy is null) return No("customer-order-reject-policy-missing");
        if (!policy.AutoRejectEnabled) return No("customer-order-reject-disabled");
        if (!policy.UserExplicitlyConfirmedIrreversibleReject) return No("customer-order-reject-not-explicitly-confirmed");
        if (evidence is null) return No("customer-order-reject-evidence-missing");
        if (evidence.NpcId <= 0 || evidence.NowUnixMs <= 0) return No("customer-order-reject-arguments-invalid");
        if (!evidence.SessionAndGuardAllow) return No("customer-order-reject-session-or-guard-blocks");
        if (evidence.CanSafelyRejectConfirmed != CustomerOrderTriState.Yes) return No("customer-order-reject-safety-unconfirmed");
        if (evidence.PendingOrUncertainAttemptBlocks) return No("customer-order-reject-pending-or-uncertain-blocks");
        if (!evidence.CooldownLedgerWritableConfirmed) return No("customer-order-reject-cooldown-ledger-not-writable");
        if (!CustomerOrderRejectCooldownRules.IsValid(evidence.Cooldowns)) return No("customer-order-reject-cooldown-unavailable");
        if (CustomerOrderRejectCooldownRules.IsBlocked(evidence.Cooldowns, evidence.NpcId, evidence.NowUnixMs)) return No("customer-order-reject-cooldown-active");
        return new(true, "customer-order-reject-admission-further-checks-candidate");
    }

    private static CustomerOrderRejectAdmissionDecision No(string reason) => new(false, reason);
}
