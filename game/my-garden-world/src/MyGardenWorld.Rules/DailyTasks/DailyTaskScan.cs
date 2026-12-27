namespace MyGardenWorld.Rules.DailyTasks;

public sealed record DailyTaskTaskScan(
    long Id,
    long? ConfigType,
    double? ConfigScore,
    double? TargetCount,
    double? Progress,
    long? RawStatus,
    bool Complete,
    bool Received,
    bool CanReceive,
    IReadOnlyList<string> Reasons);

/// <summary>Pure read-only daily task report. It exposes no requester, executor, box action, or enter route.</summary>
public sealed record DailyTaskScanReport(
    string StepName,
    bool ScanOnly,
    bool RequestAttempted,
    bool WritesSupported,
    string Phase,
    DateOnly BusinessDay,
    bool SameBusinessDay,
    bool LedgerKnown,
    bool ConfigAvailable,
    double? StateScore,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<DailyTaskTaskScan> Tasks,
    IReadOnlyList<long> CandidateTaskIds,
    int CandidateCount);

/// <summary>
/// Read-only scan based on taskTot.dly taskMap/progress/recvMap and strict config definitions.
/// Date ownership is explicit: callers supply the business day and timezone, no clock or ambient timezone is read.
/// </summary>
public static class DailyTaskScanPlanner
{
    public static DailyTaskScanReport Scan(
        System.Text.Json.Nodes.JsonNode? syncValue,
        DailyTaskStaticConfig? config,
        DateOnly businessDay,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var reasons = new List<string>();
        if (config is null || !config.Available)
        {
            reasons.Add(config?.Error ?? "daily-task-config-unavailable");
        }

        if (!DailyTaskSnapshotReader.TryRead(syncValue, out var snapshot, out var ledgerError))
        {
            reasons.Add(ledgerError ?? "daily-task-ledger-incomplete");
            return Blocked(businessDay, config, reasons, ledgerKnown: false);
        }

        var resolvedDay = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(snapshot.RefreshUnixMs), timeZone).DateTime);
        var sameDay = resolvedDay == businessDay;
        if (!sameDay)
        {
            reasons.Add("daily-task-ledger-stale-or-unknown-day");
        }

        if (config is null || !config.Available || !sameDay)
        {
            return Blocked(businessDay, config, reasons, ledgerKnown: true, snapshot.StateScore, sameDay);
        }

        var tasks = new List<DailyTaskTaskScan>();
        var candidateIds = new List<long>();
        foreach (var entry in snapshot.TaskMap.Values.OrderBy(static entry => entry.Id))
        {
            var definition = config.FindTask(entry.Id);
            var taskReasons = new List<string>();
            if (entry.Error is not null)
            {
                taskReasons.Add(entry.Error);
            }

            if (definition is null)
            {
                taskReasons.Add("daily-task-config-missing");
            }

            if (entry.Status is not null && entry.Status != 1)
            {
                taskReasons.Add("daily-task-status-not-claimable");
            }

            double? progress = definition is not null && snapshot.Progress.TryGetValue(definition.Type, out var value) ? value : null;
            if (definition is not null && progress is null)
            {
                taskReasons.Add("daily-task-progress-missing");
            }

            var received = snapshot.RecvMapKeys.Contains(entry.Id)
                || (definition is not null && snapshot.RecvMapKeys.Contains(definition.Type));
            if (received)
            {
                taskReasons.Add("daily-task-already-received");
            }

            var complete = definition is not null
                && entry.TargetCount is { } target
                && progress is { } actual
                && actual >= target;
            if (definition is not null && entry.TargetCount is not null && progress is not null && !complete)
            {
                taskReasons.Add("daily-task-not-complete");
            }

            var canReceive = taskReasons.Count == 0 && complete && !received;
            if (canReceive)
            {
                candidateIds.Add(entry.Id);
            }

            tasks.Add(new DailyTaskTaskScan(
                entry.Id,
                definition?.Type,
                definition?.Score,
                entry.TargetCount,
                progress,
                entry.Status,
                complete,
                received,
                canReceive,
                taskReasons));
        }

        return new DailyTaskScanReport(
            "dailyTaskOnlyScan",
            true,
            false,
            false,
            "scan-observed",
            businessDay,
            true,
            true,
            true,
            snapshot.StateScore,
            reasons,
            tasks,
            candidateIds,
            candidateIds.Count);
    }

    private static DailyTaskScanReport Blocked(
        DateOnly businessDay,
        DailyTaskStaticConfig? config,
        IReadOnlyList<string> reasons,
        bool ledgerKnown,
        double? stateScore = null,
        bool sameDay = false) =>
        new(
            "dailyTaskOnlyScan",
            true,
            false,
            false,
            "scan-blocked",
            businessDay,
            sameDay,
            ledgerKnown,
            config?.Available == true,
            stateScore,
            reasons,
            Array.Empty<DailyTaskTaskScan>(),
            Array.Empty<long>(),
            0);
}
