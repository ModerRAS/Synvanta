namespace MyGardenWorld.Rules.PalaceOrders;

public enum MainTaskRewardFact { Unknown = 0, No = 1, Yes = 2 }

public sealed record MainTaskRewardPolicy(bool Enabled = false, long? ExplicitVerifiedTypeId = null);

public sealed record MainTaskRewardEvidence(
    long? TaskId,
    long? TypeId,
    long? CurrentProgress,
    long? TargetValue,
    MainTaskRewardFact ConfigKnown,
    MainTaskRewardFact LedgerKnown,
    MainTaskRewardFact AlreadyClaimed,
    bool PendingBlocks);

public sealed record MainTaskRewardDecision(bool Eligible, string Reason);

/// <summary>
/// Pure default-off main-task reward candidate check. Only explicitly verified resident-order main task types
/// 1009/3006 are supported; legacy upgrade type 2 is never eligible here even when listed. No config, ledger read
/// or gs.taskMain.recv is performed.
/// </summary>
public static class MainTaskRewardEligibilityRules
{
    public const int ResidentOrderType = 1009;
    public const int ResidentOrderVariantType = 3006;
    public const int LegacyUpgradeType = 2;

    public static bool IsSupportedResidentType(long typeId) => typeId is ResidentOrderType or ResidentOrderVariantType;

    public static MainTaskRewardDecision Evaluate(MainTaskRewardPolicy? policy, MainTaskRewardEvidence? evidence)
    {
        if (policy is null) return No("main-task-policy-missing");
        if (policy.ExplicitVerifiedTypeId is { } verified && !IsSupportedResidentType(verified)) return No("main-task-policy-invalid");
        if (policy.Enabled && policy.ExplicitVerifiedTypeId is null) return No("main-task-policy-invalid");
        if (!policy.Enabled) return No("main-task-reward-disabled");
        if (evidence is null) return No("main-task-evidence-missing");
        if (evidence.TaskId is not > 0) return No("main-task-id-invalid");
        if (evidence.TypeId is not { } type || !IsSupportedResidentType(type)) return No("main-task-type-not-supported");
        if (type != policy.ExplicitVerifiedTypeId) return No("main-task-type-not-explicitly-verified");
        if (evidence.ConfigKnown != MainTaskRewardFact.Yes) return No("main-task-config-not-explicit");
        if (evidence.LedgerKnown != MainTaskRewardFact.Yes) return No("main-task-ledger-not-explicit");
        if (evidence.AlreadyClaimed != MainTaskRewardFact.No) return No("main-task-claimed-or-unknown");
        if (evidence.PendingBlocks) return No("main-task-pending-blocks");
        if (evidence.TargetValue is not > 0) return No("main-task-target-invalid");
        if (evidence.CurrentProgress is not >= 0) return No("main-task-progress-unknown-or-invalid");
        if (evidence.CurrentProgress < evidence.TargetValue) return No("main-task-not-reached");
        return new(true, "main-task-reward-further-checks-candidate");
    }

    private static MainTaskRewardDecision No(string reason) => new(false, reason);
}
