using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

public enum MonthFlowerReservationStatus { Reserved = 0, Ineligible = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record MonthFlowerReservationResult(MonthFlowerReservationStatus Status, string Reason, MonthFlowerAttemptState? State, MonthFlowerPurchaseEligibility? Eligibility, MonthFlowerLedgerStatus ProjectedLedgerStatus);

/// <summary>
/// Acquires the cooperating OS lease, loads the attempt file, projects its ledger, evaluates the default-off
/// purchase rules and only then leaves one durable pending reservation. It never creates or sends a request.
/// </summary>
public static class MonthFlowerGuardedReservation
{
    public static MonthFlowerReservationResult Reserve(MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence, MonthFlowerAttemptFileStore? store)
    {
        if (policy is null || policy.MaxPriceYuanbao <= 0 || policy.MaxPriceYuanbao > MonthFlowerPurchasePolicy.InitialHardPriceLimit || policy.ExpectedFlowerId is <= 0)
            return Early("month-flower-policy-invalid");
        if (!policy.Enabled) return Early("month-flower-purchase-disabled");
        if (evidence is null) return Early("month-flower-evidence-missing");
        var preliminary = MonthFlowerPurchaseEligibilityRules.Evaluate(policy, evidence with { LedgerStatus = MonthFlowerLedgerStatus.Unknown });
        if (preliminary.Reason != "month-flower-ledger-not-clean-or-confirmed-other") return Early(preliminary.Reason, preliminary);
        if (store is null) return new(MonthFlowerReservationStatus.Unavailable, "month-flower-attempt-store-missing", null, null, MonthFlowerLedgerStatus.Unknown);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(MonthFlowerReservationStatus.Unavailable, leaseError ?? "month-flower-attempt-lock-unavailable", null, null, MonthFlowerLedgerStatus.Unknown);
        var read = store.Read();
        if (read.Status == MonthFlowerAttemptFileStatus.Invalid) return new(MonthFlowerReservationStatus.Unavailable, read.Error ?? "month-flower-attempt-file-invalid", null, null, MonthFlowerLedgerStatus.Unknown);
        var state = read.Status == MonthFlowerAttemptFileStatus.Missing ? MonthFlowerAttemptRules.Empty : read.State!;
        if (!MonthFlowerAttemptRules.IsValid(state)) return new(MonthFlowerReservationStatus.Unavailable, "month-flower-attempt-state-invalid", null, null, MonthFlowerLedgerStatus.Unknown);
        var projected = MonthFlowerLedgerProjectionRules.Project(state, evidence.FlowerId);
        var eligibility = MonthFlowerPurchaseEligibilityRules.Evaluate(policy, evidence with { LedgerStatus = projected, AttemptsThisCycle = state.AttemptsThisCycle });
        if (!eligibility.Eligible) return new(MonthFlowerReservationStatus.Ineligible, eligibility.Reason, state, eligibility, projected);
        var next = MonthFlowerAttemptRules.Reserve(state, evidence.FlowerId!.Value);
        if (!next.Accepted) return new(MonthFlowerReservationStatus.Ineligible, next.Reason, state, eligibility, projected);
        try { store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new(MonthFlowerReservationStatus.PersistenceFailed, "month-flower-attempt-persist-failed", null, eligibility, projected); }
        var verify = store.Read();
        if (verify.Status != MonthFlowerAttemptFileStatus.Valid || !Equals(verify.State, next.State))
            return new(MonthFlowerReservationStatus.PersistenceUnverified, "month-flower-attempt-persist-unverified", null, eligibility, projected);
        return new(MonthFlowerReservationStatus.Reserved, next.Reason, next.State, eligibility, projected);
    }

    private static MonthFlowerReservationResult Early(string reason, MonthFlowerPurchaseEligibility? eligibility = null) =>
        new(MonthFlowerReservationStatus.Ineligible, reason, null, eligibility ?? new(false, reason), MonthFlowerLedgerStatus.Unknown);
}
