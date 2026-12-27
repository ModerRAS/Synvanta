using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Tests;

public sealed class CultivationEligibilityRulesTests
{
    private static CultivationStartEvidence ReadyStart() => new(501, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, 0, false, null);
    private static CultivationRecvEvidence ReadyRecv() => new(501, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, false, null);
    private static readonly CultivationStartPolicy StartOn = new(true); private static readonly CultivationRecvPolicy RecvOn = new(true);

    [Fact]
    public void Start_is_default_off_missing_unknown_or_invalid_facts_never_candidate_and_constants_match()
    {
        Assert.False(new CultivationStartPolicy().Enabled); Assert.Equal(1, CultivationStartEligibilityRules.MaxPerRound); Assert.Equal(3, CultivationStartEligibilityRules.MaxPerDay); Assert.Equal(1_800_000L, CultivationStartEligibilityRules.FailureCooldownMs); Assert.Equal(86_400_000L, CultivationStartEligibilityRules.DayWindowMs); Assert.Equal(120_000L, CultivationStartEligibilityRules.MaturitySafetyMarginMs);
        Assert.Equal("cultivation-start-disabled", CultivationStartEligibilityRules.Evaluate(new(), ReadyStart()).Reason); Assert.Equal("cultivation-start-policy-missing", CultivationStartEligibilityRules.Evaluate(null, ReadyStart()).Reason); Assert.Equal("cultivation-start-evidence-missing", CultivationStartEligibilityRules.Evaluate(StartOn, null).Reason);
        foreach (var id in new long?[] { null, 0, -1 }) Assert.Equal("cultivation-start-flower-invalid", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { FlowerId = id }).Reason);
        foreach (var v in new[] { CultivationFact.No, CultivationFact.Unknown, (CultivationFact)99 })
        { Assert.Equal("cultivation-start-snapshot-not-fresh", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { SnapshotFresh = v }).Reason); Assert.Equal("cultivation-start-clock-untrusted", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { ClockTrusted = v }).Reason); Assert.Equal("cultivation-start-order-demand-not-explicit", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { OrderRequiresMissingNewFlower = v }).Reason); Assert.Equal("cultivation-start-materials-not-explicitly-sufficient", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { MaterialsSufficient = v }).Reason); }
        var ok = CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart()); Assert.True(ok.Eligible); Assert.Equal("cultivation-start-further-checks-candidate", ok.Reason);
    }

    [Fact]
    public void Start_enforces_round_daily_pending_and_failure_cooldown_boundaries()
    {
        Assert.Equal("cultivation-start-pending-blocks", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { PendingOrUnknownAttemptBlocks = true }).Reason);
        Assert.Equal("cultivation-start-attempt-count-invalid", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsThisRound = -1 }).Reason); Assert.Equal("cultivation-start-attempt-count-invalid", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsToday = -1 }).Reason);
        Assert.Equal("cultivation-start-round-limit", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsThisRound = 1, AttemptsToday = 2 }).Reason);
        Assert.Equal("cultivation-start-daily-limit", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsThisRound = 0, AttemptsToday = 3 }).Reason); Assert.Equal("cultivation-start-daily-limit", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsToday = 4 }).Reason);
        Assert.True(CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { AttemptsToday = 2 }).Eligible);
        Assert.Equal("cultivation-start-clock-invalid", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { NowUnixMs = 0 }).Reason);
        foreach (var bad in new long?[] { 0, -1 }) Assert.Equal("cultivation-start-cooldown-invalid", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { FailureBlockedUntilUnixMs = bad }).Reason);
        Assert.Equal("cultivation-start-failure-cooldown", CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { FailureBlockedUntilUnixMs = 1_000_001 }).Reason); Assert.True(CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { FailureBlockedUntilUnixMs = 1_000_000 }).Eligible); Assert.True(CultivationStartEligibilityRules.Evaluate(StartOn, ReadyStart() with { FailureBlockedUntilUnixMs = 1 }).Eligible);
    }

    [Fact]
    public void Recv_is_default_off_requires_observed_completion_and_obeys_round_and_failure_cooldown()
    {
        Assert.False(new CultivationRecvPolicy().Enabled); Assert.Equal(1, CultivationRecvEligibilityRules.MaxPerRound); Assert.Equal(1_800_000L, CultivationRecvEligibilityRules.FailureCooldownMs); Assert.Equal("cultivation-recv-disabled", CultivationRecvEligibilityRules.Evaluate(new(), ReadyRecv()).Reason); Assert.Equal("cultivation-recv-policy-missing", CultivationRecvEligibilityRules.Evaluate(null, ReadyRecv()).Reason); Assert.Equal("cultivation-recv-evidence-missing", CultivationRecvEligibilityRules.Evaluate(RecvOn, null).Reason);
        var ok = CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv()); Assert.True(ok.Eligible); Assert.Equal("cultivation-recv-further-checks-candidate", ok.Reason);
        foreach (var id in new long?[] { null, 0, -1 }) Assert.Equal("cultivation-recv-flower-invalid", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { FlowerId = id }).Reason);
        foreach (var v in new[] { CultivationFact.No, CultivationFact.Unknown, (CultivationFact)99 })
        { Assert.Equal("cultivation-recv-snapshot-not-fresh", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { SnapshotFresh = v }).Reason); Assert.Equal("cultivation-recv-clock-untrusted", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { ClockTrusted = v }).Reason); Assert.Equal("cultivation-recv-not-explicitly-ready", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { ServerObservedReadyToRecv = v }).Reason); }
        Assert.Equal("cultivation-recv-pending-blocks", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { PendingOrUnknownAttemptBlocks = true }).Reason); Assert.Equal("cultivation-recv-attempt-count-invalid", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { AttemptsThisRound = -1 }).Reason); Assert.Equal("cultivation-recv-round-limit", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { AttemptsThisRound = 1 }).Reason); Assert.Equal("cultivation-recv-clock-invalid", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { NowUnixMs = 0 }).Reason);
        foreach (var bad in new long?[] { 0, -1 }) Assert.Equal("cultivation-recv-cooldown-invalid", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { FailureBlockedUntilUnixMs = bad }).Reason);
        Assert.Equal("cultivation-recv-failure-cooldown", CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { FailureBlockedUntilUnixMs = 1_000_001 }).Reason); Assert.True(CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { FailureBlockedUntilUnixMs = 1_000_000 }).Eligible); Assert.True(CultivationRecvEligibilityRules.Evaluate(RecvOn, ReadyRecv() with { FailureBlockedUntilUnixMs = 1 }).Eligible);
    }
}
