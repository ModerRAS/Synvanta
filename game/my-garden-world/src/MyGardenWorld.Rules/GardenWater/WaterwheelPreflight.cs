using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Explicit opt-in required. Midnight flush applies to ordinary buckets only; no video-skip policy exists.</summary>
public sealed record WaterwheelPreflightPolicy(bool Enabled = false, long WaterThreshold = 16, bool AllowOrdinaryBucketReceive = false,
    bool AllowOrdinaryMidnightFlush = false, long FlushBeforeResetMinutes = WaterwheelMidnightFlushRules.DefaultWindowMinutes,
    int MaxReceivesPerCycle = 8, int FlushMinimumReceivesPerCycle = 60);

public sealed record WaterwheelPlannedRequest(string Interface, long BucketNo)
{
    public const string RecvInterface = "gs.waterwheel.recv";
}

public sealed record WaterwheelPreflightReport(
    bool PreflightOnly,
    bool WritesSupported,
    string Phase,
    string? Reason,
    WaterwheelServerStateRead? ServerState,
    WaterwheelQuotaProjection? Quota,
    WaterwheelBucketGenerationState? NextLocalState,
    long? CandidateBucketNo,
    bool CandidateIsVideo,
    WaterwheelPlannedRequest? PlannedRequest,
    WaterwheelMidnightFlushWindow? FlushWindow = null)
{
    public const string PhaseBlocked = "waterwheel-preflight-blocked";
    public const string PhaseReady = "waterwheel-preflight-ready";
    public bool Ready => Phase == PhaseReady && PlannedRequest is not null;
}

/// <summary>Default-disabled pure preflight for ordinary low-water buckets. Never sends or persists anything.</summary>
public static class WaterwheelPreflightPlanner
{
    public static WaterwheelPreflightReport Plan(
        JsonNode? syncValue,
        WaterwheelBucketGenerationState? previousLocalState,
        WaterwheelStaticConfig? config,
        WaterAuthorityState? waterAuthority,
        WaterwheelBucketFailureState? failureState,
        WaterwheelPreflightPolicy? policy,
        long nowUnixMs,
        TimeZoneInfo timeZone,
        int attemptsTakenThisCycle = 0)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        policy ??= new WaterwheelPreflightPolicy();
        if (!policy.Enabled) return Blocked("waterwheel-disabled");
        if (policy.WaterThreshold < 0) return Blocked("waterwheel-policy-threshold-invalid");
        if (attemptsTakenThisCycle < 0 || policy.MaxReceivesPerCycle < 1 || policy.FlushMinimumReceivesPerCycle < 1)
            return Blocked("waterwheel-policy-cycle-budget-invalid");
        if (config is null || !config.Available) return Blocked("waterwheel-config-unavailable");
        var server = WaterwheelServerStateReader.Read(syncValue);
        if (!server.Known) return Blocked("waterwheel-server-state-unavailable", server);
        var quota = WaterwheelQuotaPlanner.Evaluate(server, config);
        if (!quota.Known) return Blocked("waterwheel-server-quota-unavailable", server, quota);
        var generation = WaterwheelBucketGenerationRules.Plan(previousLocalState, quota.RemainingClaimCount, config, nowUnixMs, timeZone);
        if (!generation.Valid || generation.State is null)
            return Blocked(generation.Reason ?? "waterwheel-generation-invalid", server, quota);
        var nextLocal = generation.State;
        if (quota.RemainingClaimCount == 0 || quota.NextClaimOrdinalCandidate is null)
            return Blocked("waterwheel-daily-claim-quota-exhausted", server, quota, nextLocal);
        var candidate = quota.NextClaimOrdinalCandidate.Value;
        if (nextLocal.StoredBucketCount <= 0) return Blocked("waterwheel-no-locally-estimated-bucket", server, quota, nextLocal);
        var isVideo = quota.NextCandidateMarkedVideo;
        if (failureState is not null && !WaterwheelBucketFailureRules.IsValidState(failureState))
            return Blocked("waterwheel-failure-state-invalid", server, quota, nextLocal, candidate, isVideo);
        if (WaterwheelBucketFailureRules.IsPending(failureState, candidate, nowUnixMs, timeZone))
            return Blocked("waterwheel-receive-backoff-active", server, quota, nextLocal, candidate, isVideo);
        if (isVideo) return Blocked("waterwheel-video-bucket-skip-not-implemented", server, quota, nextLocal, candidate, true);
        if (!policy.AllowOrdinaryBucketReceive)
            return Blocked("waterwheel-ordinary-receive-not-enabled", server, quota, nextLocal, candidate);
        if (waterAuthority is not { CanConfirmReceipt: true, Count: >= 0 } authority)
            return Blocked("waterwheel-authority-unavailable", server, quota, nextLocal, candidate);
        WaterwheelMidnightFlushWindow? flush = null;
        if (policy.AllowOrdinaryMidnightFlush)
        {
            flush = WaterwheelMidnightFlushRules.Evaluate(nowUnixMs, timeZone, policy.FlushBeforeResetMinutes);
            if (!flush.Valid) return Blocked("waterwheel-flush-window-invalid", server, quota, nextLocal, candidate, flush: flush);
        }
        if (authority.Count.Value >= policy.WaterThreshold && flush?.Active != true)
            return Blocked("waterwheel-water-sufficient", server, quota, nextLocal, candidate, flush: flush);
        var effectiveCycleLimit = flush?.Active == true
            ? Math.Max(policy.MaxReceivesPerCycle, policy.FlushMinimumReceivesPerCycle)
            : policy.MaxReceivesPerCycle;
        if (attemptsTakenThisCycle >= effectiveCycleLimit)
            return Blocked("waterwheel-cycle-receive-limit-reached", server, quota, nextLocal, candidate, flush: flush);
        return new(true, false, WaterwheelPreflightReport.PhaseReady, null, server, quota, nextLocal, candidate, false,
            new WaterwheelPlannedRequest(WaterwheelPlannedRequest.RecvInterface, candidate), flush);
    }

    private static WaterwheelPreflightReport Blocked(string reason, WaterwheelServerStateRead? server = null,
        WaterwheelQuotaProjection? quota = null, WaterwheelBucketGenerationState? nextLocal = null,
        long? candidate = null, bool isVideo = false, WaterwheelMidnightFlushWindow? flush = null) =>
        new(true, false, WaterwheelPreflightReport.PhaseBlocked, reason, server, quota, nextLocal, candidate, isVideo, null, flush);
}
