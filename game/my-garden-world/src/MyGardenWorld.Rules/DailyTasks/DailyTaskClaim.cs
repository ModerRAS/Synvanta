using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.DailyTasks;

/// <summary>Explicit task-claim opt-in. No box, enter or ordinary-round switch is exposed by this slice.</summary>
public sealed record DailyTaskClaimPolicy(bool AllowTaskClaim)
{
    public static DailyTaskClaimPolicy Disabled { get; } = new(false);
}

/// <summary>The only planned request shape is gs.taskDly.recv {id}; candidate ids are not sent as an array.</summary>
public sealed record DailyTaskPlannedRequest(long Id);

public sealed record DailyTaskClaimDecision(
    string Action,
    string Phase,
    IReadOnlyList<string> Reasons,
    bool ScanKnown,
    IReadOnlyList<long> CandidateTaskIds,
    long? SelectedTaskId,
    long? SelectedType,
    double? TargetCount,
    double? Progress,
    double? TaskScore,
    IReadOnlyList<DailyTaskPlannedRequest> Requests)
{
    public bool CanDispatchSingleClaim => Action == DailyTaskClaimPlanner.ActionRecv && Requests.Count == 1;
}

/// <summary>After an authoritative correlated snapshot, only recvMap evidence for this task/type can confirm.</summary>
public sealed record DailyTaskClaimResponseEvidence(
    bool Rejected,
    bool LedgerKnown,
    bool TaskKnown,
    long TaskId,
    long Type,
    bool AfterReceived,
    bool Confirmed);

/// <summary>
/// Pure single-task claim gate. It selects the smallest candidate task id from the read-only scan,
/// plans at most one recv, never plans boxes and exposes no enter/refresh route.
/// </summary>
public static class DailyTaskClaimPlanner
{
    public const string ActionNone = "none";
    public const string ActionRecv = "recv";
    public const string Interface = "gs.taskDly.recv";
    public const int MaxRequestsPerPlanningCall = 1;

    public static DailyTaskClaimDecision Plan(
        JsonNode? syncValue,
        DailyTaskStaticConfig? config,
        DateOnly businessDay,
        TimeZoneInfo timeZone,
        DailyTaskClaimPolicy? policy)
    {
        var scan = DailyTaskScanPlanner.Scan(syncValue, config, businessDay, timeZone);
        var scanKnown = scan.Phase == "scan-observed";
        if (policy is null || !policy.AllowTaskClaim)
        {
            return new DailyTaskClaimDecision(ActionNone, "disabled", ["daily-task-claim-disabled"], scanKnown,
                Array.Empty<long>(), null, null, null, null, null, Array.Empty<DailyTaskPlannedRequest>());
        }

        if (!scanKnown)
        {
            return new DailyTaskClaimDecision(ActionNone, "preflight-blocked", scan.Reasons.Count > 0 ? scan.Reasons : ["daily-task-scan-blocked"],
                false, Array.Empty<long>(), null, null, null, null, null, Array.Empty<DailyTaskPlannedRequest>());
        }

        if (scan.CandidateTaskIds.Count == 0)
        {
            return new DailyTaskClaimDecision(ActionNone, "no-eligible", ["daily-task-no-eligible"],
                true, Array.Empty<long>(), null, null, null, null, null, Array.Empty<DailyTaskPlannedRequest>());
        }

        var selectedId = scan.CandidateTaskIds[0];
        var task = scan.Tasks.Single(item => item.Id == selectedId);
        if (!task.CanReceive
            || task.ConfigType is not { } type
            || task.TargetCount is not { } target
            || task.Progress is not { } progress
            || task.ConfigScore is not { } score)
        {
            return new DailyTaskClaimDecision(ActionNone, "preflight-blocked", ["daily-task-selected-candidate-invalid"],
                true, scan.CandidateTaskIds, null, null, null, null, null, Array.Empty<DailyTaskPlannedRequest>());
        }

        return new DailyTaskClaimDecision(
            ActionRecv,
            "eligible",
            ["daily-task-complete-unclaimed"],
            true,
            scan.CandidateTaskIds,
            selectedId,
            type,
            target,
            progress,
            score,
            [new DailyTaskPlannedRequest(selectedId)]);
    }

    public static DailyTaskClaimResponseEvidence SummarizeResponse(
        string? errorMessage,
        JsonNode? value,
        long taskId,
        long type,
        double expectedTarget,
        bool wasReceivedBefore)
    {
        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new DailyTaskClaimResponseEvidence(true, false, false, taskId, type, false, false);
        }

        if (taskId <= 0 || taskId > 9_007_199_254_740_991
            || type <= 0 || type > 9_007_199_254_740_991
            || !double.IsFinite(expectedTarget) || expectedTarget <= 0
            || !DailyTaskSnapshotReader.TryRead(value, out var snapshot, out _))
        {
            return new DailyTaskClaimResponseEvidence(false, false, false, taskId, type, false, false);
        }

        var taskKnown = snapshot.TaskMap.TryGetValue(taskId, out var entry)
            && entry.Error is null
            && entry.TargetCount == expectedTarget
            && (entry.TaskId is null || entry.TaskId == taskId)
            && entry.Status is null or 1 or 3;
        var afterReceived = snapshot.RecvMapKeys.Contains(taskId) || snapshot.RecvMapKeys.Contains(type);
        return new DailyTaskClaimResponseEvidence(
            false,
            true,
            taskKnown,
            taskId,
            type,
            afterReceived,
            taskKnown && afterReceived && !wasReceivedBefore);
    }
}
