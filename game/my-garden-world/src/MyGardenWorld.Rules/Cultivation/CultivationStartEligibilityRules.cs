namespace MyGardenWorld.Rules.Cultivation;

public enum CultivationFact { Unknown = 0, No = 1, Yes = 2 }

public sealed record CultivationStartPolicy(bool Enabled = false);

public sealed record CultivationStartEvidence(
    long? FlowerId,
    CultivationFact OrderRequiresMissingNewFlower,
    CultivationFact MaterialsSufficient,
    CultivationFact SnapshotFresh,
    CultivationFact ClockTrusted,
    long NowUnixMs,
    int AttemptsThisRound,
    int AttemptsToday,
    bool PendingOrUnknownAttemptBlocks,
    long? FailureBlockedUntilUnixMs);

public sealed record CultivationGateDecision(bool Eligible, string Reason);

/// <summary>Pure default-off candidate check for gs.cultivate.cultivate. It does not read orders, materials, sync or send.</summary>
public static class CultivationStartEligibilityRules
{
    public const int MaxPerRound = 1; public const int MaxPerDay = 3; public const long FailureCooldownMs = 30 * 60 * 1000L;
    public const long DayWindowMs = 24 * 60 * 60 * 1000L; public const long MaturitySafetyMarginMs = 2 * 60 * 1000L;

    public static CultivationGateDecision Evaluate(CultivationStartPolicy? policy, CultivationStartEvidence? evidence)
    {
        if (policy is null) return Blocked("cultivation-start-policy-missing");
        if (!policy.Enabled) return Blocked("cultivation-start-disabled");
        if (evidence is null) return Blocked("cultivation-start-evidence-missing");
        if (evidence.FlowerId is not { } id || id <= 0) return Blocked("cultivation-start-flower-invalid");
        if (evidence.SnapshotFresh != CultivationFact.Yes) return Blocked("cultivation-start-snapshot-not-fresh");
        if (evidence.ClockTrusted != CultivationFact.Yes) return Blocked("cultivation-start-clock-untrusted");
        if (evidence.OrderRequiresMissingNewFlower != CultivationFact.Yes) return Blocked("cultivation-start-order-demand-not-explicit");
        if (evidence.MaterialsSufficient != CultivationFact.Yes) return Blocked("cultivation-start-materials-not-explicitly-sufficient");
        if (evidence.PendingOrUnknownAttemptBlocks) return Blocked("cultivation-start-pending-blocks");
        if (evidence.AttemptsThisRound < 0 || evidence.AttemptsToday < 0) return Blocked("cultivation-start-attempt-count-invalid");
        if (evidence.AttemptsThisRound >= MaxPerRound) return Blocked("cultivation-start-round-limit");
        if (evidence.AttemptsToday >= MaxPerDay) return Blocked("cultivation-start-daily-limit");
        if (evidence.NowUnixMs <= 0) return Blocked("cultivation-start-clock-invalid");
        if (evidence.FailureBlockedUntilUnixMs is <= 0) return Blocked("cultivation-start-cooldown-invalid");
        if (evidence.FailureBlockedUntilUnixMs is { } until && until > evidence.NowUnixMs) return Blocked("cultivation-start-failure-cooldown");
        return new(true, "cultivation-start-further-checks-candidate");
    }

    private static CultivationGateDecision Blocked(string reason) => new(false, reason);
}
