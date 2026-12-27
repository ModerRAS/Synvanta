namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeAttemptPhase { Pending = 0, Dispatched = 1, Uncertain = 2, Confirmed = 3, BusinessRejected = 4 }

/// <summary>Immutable per-attempt lifecycle in memory only. No ledger, persistence, dispatch, or observation I/O.</summary>
public sealed record FlowerUpgradeAttempt(
    long AttemptId,
    long FlowerId,
    int FromLevel,
    FlowerUpgradeCostRow Cost,
    FlowerUpgradeAttemptPhase Phase,
    long? DispatchedAtUnixMs);

public sealed record FlowerUpgradeAttemptTransition(bool Accepted, string Reason, FlowerUpgradeAttempt? State);

/// <summary>At-most-once dispatch and terminal-state rules for one attempt; never starts a second attempt.</summary>
public static class FlowerUpgradeAttemptRules
{
    public static FlowerUpgradeAttemptTransition Create(long attemptId, long flowerId, int fromLevel, FlowerUpgradeCostRow? cost)
    {
        if (attemptId <= 0 || flowerId <= 0 || fromLevel < 1 || cost is null || cost.FlowerId != flowerId || cost.CurrentLevel != fromLevel
            || cost.GoldCost <= 0 || cost.EliteItemId <= 0 || cost.EliteCost <= 0)
            return Reject("flower-upgrade-attempt-invalid");
        return new(true, "flower-upgrade-attempt-pending-created", new(attemptId, flowerId, fromLevel, cost, FlowerUpgradeAttemptPhase.Pending, null));
    }

    /// <summary>Only Pending may leave toward Dispatched; Persist-before-send is the caller's responsibility.</summary>
    public static FlowerUpgradeAttemptTransition MarkDispatched(FlowerUpgradeAttempt? attempt, long nowUnixMs)
    {
        if (attempt is null || nowUnixMs <= 0 || attempt.Phase != FlowerUpgradeAttemptPhase.Pending)
            return Reject("flower-upgrade-attempt-dispatch-not-allowed", attempt);
        return new(true, "flower-upgrade-attempt-dispatched", attempt with { Phase = FlowerUpgradeAttemptPhase.Dispatched, DispatchedAtUnixMs = nowUnixMs });
    }

    public static FlowerUpgradeAttemptTransition MarkOutcomeUnknown(FlowerUpgradeAttempt? attempt) =>
        attempt is { Phase: FlowerUpgradeAttemptPhase.Dispatched }
            ? new(true, "flower-upgrade-attempt-outcome-uncertain", attempt with { Phase = FlowerUpgradeAttemptPhase.Uncertain })
            : Reject("flower-upgrade-attempt-unknown-not-allowed", attempt);

    public static FlowerUpgradeAttemptTransition RecordBusinessRejection(FlowerUpgradeAttempt? attempt) =>
        attempt is { Phase: FlowerUpgradeAttemptPhase.Dispatched }
            ? new(true, "flower-upgrade-attempt-business-rejected", attempt with { Phase = FlowerUpgradeAttemptPhase.BusinessRejected })
            : Reject("flower-upgrade-attempt-rejection-not-allowed", attempt);

    /// <summary>Only an explicit confirming evidence object can confirm; unconfirmed observations keep the in-flight phase.</summary>
    public static FlowerUpgradeAttemptTransition Observe(FlowerUpgradeAttempt? attempt, FlowerUpgradeEvidence? evidence)
    {
        if (attempt is not { Phase: FlowerUpgradeAttemptPhase.Dispatched or FlowerUpgradeAttemptPhase.Uncertain })
            return Reject("flower-upgrade-attempt-observation-not-allowed", attempt);
        if (evidence is { Confirmed: true, Kind: FlowerUpgradeEvidenceKind.ConfirmedLevelIncrease })
            return new(true, "flower-upgrade-attempt-confirmed-by-level-increase", attempt with { Phase = FlowerUpgradeAttemptPhase.Confirmed });
        return new(true, "flower-upgrade-attempt-still-awaiting-confirmation", attempt);
    }

    private static FlowerUpgradeAttemptTransition Reject(string reason, FlowerUpgradeAttempt? attempt = null) => new(false, reason, attempt);
}
