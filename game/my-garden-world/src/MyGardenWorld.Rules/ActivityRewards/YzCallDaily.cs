using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.ActivityRewards;

public sealed record YzCallActivityInstance(long BatchId, double Bms, double Ems);

/// <summary>Read-only scan of actTot.map for exactly the registered 5801 activity type.</summary>
public sealed record YzCallActivityScan(
    bool MapKnown,
    IReadOnlyList<YzCallActivityInstance> Active,
    IReadOnlyList<string> Reasons);

/// <summary>Explicit opt-in; no old default-true setting is inherited.</summary>
public sealed record YzCallDailyPolicy(bool Enabled)
{
    public static YzCallDailyPolicy Disabled { get; } = new(false);
}

/// <summary>Durable lookup result for this batchId and trusted period. Unknown/missing ledger is never fresh.</summary>
public enum YzCallAttemptState
{
    Unknown = 0,
    NotAttempted = 1,
    Attempted = 2,
}

/// <summary>The only registered request argument shape is {batchId}; it is not a generic activity framework.</summary>
public sealed record YzCallDailyPlannedRequest(long BatchId);

public sealed record YzCallDailyDecision(
    string Action,
    string Phase,
    IReadOnlyList<string> Reasons,
    bool MapKnown,
    long? SelectedBatchId,
    double? StartsAtUnixMs,
    double? EndsAtUnixMs,
    DateOnly? TrustedPeriod,
    IReadOnlyList<YzCallDailyPlannedRequest> Requests)
{
    /// <summary>True only when a pure preflight request shape is eligible; never proof of durable authorization or dispatch.</summary>
    public bool CanPlanSingleRequest => Action == YzCallDailyPlanner.ActionDailyRecv && Requests.Count == 1;
}

/// <summary>
/// Pure preflight for the sole registered activity gs.actYzCall.dailyRecv {batchId}. It reads no ambient time,
/// has no requester, does not write an attempt, and never produces another activity's interface or arguments.
/// </summary>
public static class YzCallDailyPlanner
{
    public const string Interface = "gs.actYzCall.dailyRecv";
    public const long TmpType = 5801;
    public const long MaxSafeInteger = 9_007_199_254_740_991;
    public const string ActionNone = "none";
    public const string ActionDailyRecv = "dailyRecv";
    public const int MaxRequestsPerPlanningCall = 1;

    public static YzCallActivityScan Scan(JsonNode? syncValue, long nowUnixMs)
    {
        if (syncValue is not JsonObject root
            || root["actTot"] is not JsonObject total
            || total["map"] is not JsonObject map)
        {
            return new YzCallActivityScan(false, Array.Empty<YzCallActivityInstance>(), ["yzcall-activity-map-missing"]);
        }

        var active = new List<YzCallActivityInstance>();
        var reasons = new List<string>();
        foreach (var pair in map)
        {
            if (pair.Value is not JsonObject row
                || !TryReal(row["tmpType"], out var tmpType)
                || tmpType != TmpType)
            {
                continue;
            }

            if (!TryReal(row["bms"], out var bms) || !double.IsFinite(bms) || bms <= 0 || bms > MaxSafeInteger
                || !TryReal(row["ems"], out var ems) || !double.IsFinite(ems) || ems <= 0 || ems > MaxSafeInteger
                || bms >= ems)
            {
                reasons.Add("yzcall-instance-period-invalid");
                continue;
            }

            long batchId;
            if (row.TryGetPropertyValue("batchId", out var batchNode) && batchNode is not null)
            {
                if (batchNode is not JsonValue batchValue
                    || !TryIntegral(batchValue, out batchId)
                    || batchId <= 0 || batchId > MaxSafeInteger)
                {
                    reasons.Add("yzcall-instance-batchid-invalid");
                    continue;
                }
            }
            else if (!long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out batchId)
                || batchId <= 0 || batchId > MaxSafeInteger
                || !string.Equals(pair.Key, batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                reasons.Add("yzcall-instance-batchid-invalid");
                continue;
            }

            if (nowUnixMs < bms || nowUnixMs >= ems)
            {
                continue;
            }

            active.Add(new YzCallActivityInstance(batchId, bms, ems));
        }

        return new YzCallActivityScan(true, active, reasons);
    }

    public static YzCallDailyDecision Plan(
        JsonNode? syncValue,
        long nowUnixMs,
        DateOnly? trustedPeriod,
        YzCallAttemptState attemptState,
        YzCallDailyPolicy? policy)
    {
        if (policy is null || !policy.Enabled)
        {
            return Blocked("disabled", ["yzcall-daily-claim-disabled"], MapKnown: false, null, trustedPeriod);
        }

        if (trustedPeriod is null)
        {
            return Blocked("preflight-blocked", ["yzcall-trusted-period-unknown"], MapKnown: false, null, trustedPeriod);
        }

        if (nowUnixMs <= 0)
        {
            return Blocked("preflight-blocked", ["yzcall-trusted-time-invalid"], MapKnown: false, null, trustedPeriod);
        }

        var scan = Scan(syncValue, nowUnixMs);
        if (!scan.MapKnown)
        {
            return Blocked("preflight-blocked", scan.Reasons, false, null, trustedPeriod);
        }

        if (scan.Reasons.Count > 0)
        {
            return Blocked("preflight-blocked", scan.Reasons, true, null, trustedPeriod);
        }

        if (scan.Active.Count == 0)
        {
            return Blocked("no-active", ["yzcall-no-active-instance"], true, null, trustedPeriod);
        }

        if (scan.Active.Count > 1)
        {
            return Blocked("ambiguous-active", ["yzcall-ambiguous-active"], true, null, trustedPeriod);
        }

        if (attemptState == YzCallAttemptState.Unknown)
        {
            return Blocked("preflight-blocked", ["yzcall-attempt-state-unknown"], true, null, trustedPeriod);
        }

        if (attemptState == YzCallAttemptState.Attempted)
        {
            return Blocked("already-attempted", ["yzcall-already-attempted-today"], true, null, trustedPeriod);
        }

        if (attemptState != YzCallAttemptState.NotAttempted)
        {
            return Blocked("preflight-blocked", ["yzcall-attempt-state-invalid"], true, null, trustedPeriod);
        }

        var activity = scan.Active[0];
        return new YzCallDailyDecision(
            ActionDailyRecv,
            "eligible",
            ["yzcall-free-reward-unattempted"],
            true,
            activity.BatchId,
            activity.Bms,
            activity.Ems,
            trustedPeriod,
            [new YzCallDailyPlannedRequest(activity.BatchId)]);
    }

    private static YzCallDailyDecision Blocked(
        string phase,
        IReadOnlyList<string> reasons,
        bool MapKnown,
        YzCallActivityInstance? selected,
        DateOnly? trustedPeriod) =>
        new(
            ActionNone,
            phase,
            reasons,
            MapKnown,
            selected?.BatchId,
            selected?.Bms,
            selected?.Ems,
            trustedPeriod,
            Array.Empty<YzCallDailyPlannedRequest>());

    private static bool TryReal(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<double>(out number))
        {
            return true;
        }

        if (value.TryGetValue<long>(out var integer))
        {
            number = integer;
            return true;
        }

        if (value.TryGetValue<int>(out var small))
        {
            number = small;
            return true;
        }

        return false;
    }

    private static bool TryIntegral(JsonValue value, out long number)
    {
        if (value.TryGetValue<long>(out number))
        {
            return true;
        }

        number = 0;
        if (value.TryGetValue<int>(out var small))
        {
            number = small;
            return true;
        }

        if (!value.TryGetValue<double>(out var real)
            || !double.IsFinite(real)
            || Math.Truncate(real) != real
            || real < long.MinValue || real > long.MaxValue)
        {
            return false;
        }

        number = (long)real;
        return true;
    }
}
