namespace MyGardenWorld.Rules.VipTiming;

public enum VipFactState { Unknown = 0, No = 1, Yes = 2 }

/// <summary>Caller-supplied facts for one VIP card-use decision. Defaults are unknown; nothing is fetched or inferred.</summary>
public sealed record VipUseCardEvidence(
    int LocalMinuteOfDay,
    long? Bag1008Quantity,
    VipFactState ServerHasActiveVip,
    int RequestsThisRun,
    bool PendingOrCooldownBlocks,
    VipFactState CrossFeatureOpportunityCleared);

public sealed record VipUseCardCandidateDecision(bool Eligible, string Reason);

/// <summary>
/// Pure conjunction for a possible VIP card use. It does not read inventory/VIP state, resolve opportunity cost,
/// write pending, classify results, or call gs.bag.use. Eligible is only an internal further-check candidate.
/// </summary>
public static class VipUseCardEligibilityRules
{
    public static VipUseCardCandidateDecision Evaluate(VipTimingUseCardPolicy? policy, VipUseCardEvidence? evidence)
    {
        if (evidence is null) return Blocked("vip-use-card-evidence-missing");
        var window = VipTimingWindowRules.Evaluate(policy, evidence.LocalMinuteOfDay);
        if (!window.EnabledForFurtherChecks) return Blocked(window.Reason);
        if (evidence.RequestsThisRun is < 0 or >= 1) return Blocked("vip-use-card-run-limit");
        if (evidence.Bag1008Quantity is null) return Blocked("vip-use-card-inventory-unknown");
        if (evidence.Bag1008Quantity <= 0) return Blocked("vip-use-card-no-card");
        if (evidence.ServerHasActiveVip == VipFactState.Yes) return Blocked("vip-use-card-already-active");
        if (evidence.ServerHasActiveVip != VipFactState.No) return Blocked("vip-use-card-active-state-unknown");
        if (evidence.PendingOrCooldownBlocks) return Blocked("vip-use-card-pending-or-cooldown");
        if (evidence.CrossFeatureOpportunityCleared != VipFactState.Yes) return Blocked("vip-use-card-cross-feature-opportunity-uncleared");
        return new(true, "vip-use-card-further-checks-candidate");
    }

    private static VipUseCardCandidateDecision Blocked(string reason) => new(false, reason);
}
