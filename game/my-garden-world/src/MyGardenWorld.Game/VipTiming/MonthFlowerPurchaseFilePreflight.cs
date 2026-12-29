using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

public sealed record MonthFlowerPurchasePreflightResult(bool Evaluated, string? Error, MonthFlowerLedgerStatus LedgerStatus, MonthFlowerPurchaseEligibility? Eligibility);

/// <summary>
/// Read-only composition of the explicit attempt file with the default-off purchase rules. It ignores the caller's
/// LedgerStatus and AttemptsThisCycle, derives them from the loaded state instead. Neither variant is atomic with
/// later spending or authority. EvaluateUnderLease reads under the store's cooperative exclusive lease so a
/// concurrent coordinator cannot interleave a write with the read; a busy lease is not evaluated.
/// </summary>
public static class MonthFlowerPurchaseFilePreflight
{
    public static MonthFlowerPurchasePreflightResult Evaluate(MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence, IMonthFlowerAttemptReadStore? store)
    {
        if (store is null) return new(false, "month-flower-attempt-store-missing", MonthFlowerLedgerStatus.Unknown, null);
        return FinishFromRead(store.Read(), policy, evidence);
    }

    public static MonthFlowerPurchasePreflightResult EvaluateUnderLease(MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence, IMonthFlowerAttemptLeasedReadStore? store)
    {
        if (store is null) return new(false, "month-flower-attempt-store-missing", MonthFlowerLedgerStatus.Unknown, null);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(false, leaseError ?? "month-flower-attempt-lock-unavailable", MonthFlowerLedgerStatus.Unknown, null);
        return FinishFromRead(store.Read(), policy, evidence);
    }

    private static MonthFlowerPurchasePreflightResult FinishFromRead(MonthFlowerAttemptFileRead read, MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence)
    {
        if (read.Status == MonthFlowerAttemptFileStatus.Invalid) return new(false, read.Error ?? "month-flower-attempt-file-invalid", MonthFlowerLedgerStatus.Unknown, null);
        var state = read.Status == MonthFlowerAttemptFileStatus.Missing ? MonthFlowerAttemptRules.Empty : read.State!;
        if (!MonthFlowerAttemptRules.IsValid(state)) return new(false, "month-flower-attempt-state-invalid", MonthFlowerLedgerStatus.Unknown, null);
        var projected = MonthFlowerLedgerProjectionRules.Project(state, evidence?.FlowerId);
        var eligibility = MonthFlowerPurchaseEligibilityRules.Evaluate(policy, evidence is null ? null : evidence with { LedgerStatus = projected, AttemptsThisCycle = state.AttemptsThisCycle });
        return new(true, null, projected, eligibility);
    }
}
