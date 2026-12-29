using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// Read-only preflight that supplies the planner's durable attempt state from the local attempt file store.
/// It never writes a reservation, sends a request or confirms a reward; a caller must explicitly reserve
/// through YzCallAttemptCoordinator before any future dispatch decision. EvaluateUnderLease reads under the
/// store's cooperative exclusive lease so a concurrent coordinator cannot interleave a write with the read;
/// a busy lease reports the lock error with an unknown attempt state, which blocks planning.
/// </summary>
public static class YzCallDailyPreflight
{
    public sealed record PreflightResult(YzCallDailyDecision Decision, YzCallAttemptState AttemptState, string? StoreError);

    public static PreflightResult Evaluate(IYzCallAttemptReadStore store, JsonNode? syncValue, long nowUnixMs,
        DateOnly? trustedPeriod, YzCallDailyPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(store);
        return FinishFromRead(store.Read(), syncValue, nowUnixMs, trustedPeriod, policy);
    }

    public static PreflightResult EvaluateUnderLease(IYzCallAttemptLeasedReadStore store, JsonNode? syncValue, long nowUnixMs,
        DateOnly? trustedPeriod, YzCallDailyPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(store);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null)
        {
            var decision = YzCallDailyPlanner.Plan(syncValue, nowUnixMs, trustedPeriod, YzCallAttemptState.Unknown, policy);
            return new(decision, YzCallAttemptState.Unknown, leaseError ?? "yzcall-attempt-file-lock-unavailable");
        }
        return FinishFromRead(store.Read(), syncValue, nowUnixMs, trustedPeriod, policy);
    }

    private static PreflightResult FinishFromRead(YzCallAttemptFileRead read, JsonNode? syncValue, long nowUnixMs,
        DateOnly? trustedPeriod, YzCallDailyPolicy? policy)
    {
        var attemptState = YzCallAttemptState.Unknown;
        if (read.Status != YzCallAttemptFileStatus.Invalid && trustedPeriod is not null)
        {
            var scan = YzCallDailyPlanner.Scan(syncValue, nowUnixMs);
            if (scan.Active.Count == 1)
                attemptState = YzCallAttemptRules.Lookup(read.Ledger ?? YzCallAttemptLedger.Empty, scan.Active[0].BatchId, trustedPeriod.Value);
        }
        var decision = YzCallDailyPlanner.Plan(syncValue, nowUnixMs, trustedPeriod, attemptState, policy);
        return new(decision, attemptState, read.Status == YzCallAttemptFileStatus.Invalid ? read.Error : null);
    }
}
