using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Cultivation;

public sealed record CultivationRecvPolicy(bool Enabled = false);

public sealed record CultivationRecvEvidence(
    long? FlowerId,
    CultivationFact SnapshotFresh,
    CultivationFact ServerObservedReadyToRecv,
    CultivationFact ClockTrusted,
    long NowUnixMs,
    int AttemptsThisRound,
    bool PendingOrUnknownAttemptBlocks,
    long? FailureBlockedUntilUnixMs);

/// <summary>Pure default-off candidate check for gs.cultivate.recv. Completion must be observed from sync, not a packet.</summary>
public static class CultivationRecvEligibilityRules
{
    public const int MaxPerRound = 1; public const long FailureCooldownMs = 30 * 60 * 1000L;

    public static CultivationGateDecision Evaluate(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence)
    {
        if (policy is null) return Blocked("cultivation-recv-policy-missing");
        if (!policy.Enabled) return Blocked("cultivation-recv-disabled");
        if (evidence is null) return Blocked("cultivation-recv-evidence-missing");
        if (evidence.FlowerId is not { } id || id <= 0) return Blocked("cultivation-recv-flower-invalid");
        if (evidence.SnapshotFresh != CultivationFact.Yes) return Blocked("cultivation-recv-snapshot-not-fresh");
        if (evidence.ClockTrusted != CultivationFact.Yes) return Blocked("cultivation-recv-clock-untrusted");
        if (evidence.ServerObservedReadyToRecv != CultivationFact.Yes) return Blocked("cultivation-recv-not-explicitly-ready");
        if (evidence.PendingOrUnknownAttemptBlocks) return Blocked("cultivation-recv-pending-blocks");
        if (evidence.AttemptsThisRound < 0) return Blocked("cultivation-recv-attempt-count-invalid");
        if (evidence.AttemptsThisRound >= MaxPerRound) return Blocked("cultivation-recv-round-limit");
        if (evidence.NowUnixMs <= 0) return Blocked("cultivation-recv-clock-invalid");
        if (evidence.FailureBlockedUntilUnixMs is <= 0) return Blocked("cultivation-recv-cooldown-invalid");
        if (evidence.FailureBlockedUntilUnixMs is { } until && until > evidence.NowUnixMs) return Blocked("cultivation-recv-failure-cooldown");
        return new(true, "cultivation-recv-further-checks-candidate");
    }

    private static CultivationGateDecision Blocked(string reason) => new(false, reason);
}
