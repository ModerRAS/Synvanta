using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

public sealed record MonthFlowerPurchasePreflightResult(bool Evaluated, string? Error, MonthFlowerLedgerStatus LedgerStatus, MonthFlowerPurchaseEligibility? Eligibility);

/// <summary>
/// Read-only composition of the explicit attempt file with the default-off purchase rules. It ignores the caller's
/// LedgerStatus and AttemptsThisCycle, derives them from the loaded state instead. The read is not leased, atomic with later spending, or authority.
/// </summary>
public static class MonthFlowerPurchaseFilePreflight
{
    public static MonthFlowerPurchasePreflightResult Evaluate(MonthFlowerPurchasePolicy? policy, MonthFlowerPurchaseEvidence? evidence, MonthFlowerAttemptFileStore? store)
    {
        if (store is null) return new(false, "month-flower-attempt-store-missing", MonthFlowerLedgerStatus.Unknown, null);
        var read = store.Read();
        if (read.Status == MonthFlowerAttemptFileStatus.Invalid) return new(false, read.Error ?? "month-flower-attempt-file-invalid", MonthFlowerLedgerStatus.Unknown, null);
        var state = read.Status == MonthFlowerAttemptFileStatus.Missing ? MonthFlowerAttemptRules.Empty : read.State!;
        if (!MonthFlowerAttemptRules.IsValid(state)) return new(false, "month-flower-attempt-state-invalid", MonthFlowerLedgerStatus.Unknown, null);
        var projected = MonthFlowerLedgerProjectionRules.Project(state, evidence?.FlowerId);
        var eligibility = MonthFlowerPurchaseEligibilityRules.Evaluate(policy, evidence is null ? null : evidence with { LedgerStatus = projected, AttemptsThisCycle = state.AttemptsThisCycle });
        return new(true, null, projected, eligibility);
    }
}
