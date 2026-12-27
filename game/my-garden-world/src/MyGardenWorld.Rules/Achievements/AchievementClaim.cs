using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Achievements;

/// <summary>
/// Explicit, disabled-by-default claim authorization policy. Old hard-coded whitelists are version
/// evidence, not automatic permission: callers must enumerate approved task IDs for this configuration.
/// Baseline excluded groups (purchase/video/ingot) can never be approved.
/// </summary>
public sealed record AchievementClaimPolicy(
    bool Enabled,
    IReadOnlyList<long> ApprovedTaskIds,
    IReadOnlyList<long>? AdditionalExcludedGroups = null)
{
    public static AchievementClaimPolicy Disabled { get; } =
        new(false, Array.Empty<long>(), Array.Empty<long>());
}

public sealed record AchievementClaimDecision(
    string Action,
    string Phase,
    IReadOnlyList<string> Reasons,
    int WhitelistCount,
    bool ScanKnown,
    IReadOnlyList<long> EligibleTaskIds,
    int EligibleCount,
    long? SelectedTaskId,
    long? SelectedGroup,
    long? BeforeRecvCount)
{
    public bool CanDispatchSingleClaim => Action == AchievementClaimPlanner.ActionRecv && SelectedTaskId is not null;
}

public sealed record AchievementClaimResponseEvidence(
    bool Rejected,
    bool RecvMapKnown,
    long? AfterRecvCount,
    bool Confirmed);

/// <summary>
/// Pure achievement claim preflight and response-evidence rules. Planning returns at most one candidate
/// id; it performs no persistence, no send, and no retry. A separate engine adapter must persist intent
/// and prove delivery before the confirmed state is recognized.
/// </summary>
public static class AchievementClaimPlanner
{
    public const string Interface = "gs.taskAch.recv";
    public const string ActionNone = "none";
    public const string ActionRecv = "recv";
    public const string PhasePreflightBlocked = "preflight-blocked";
    public const string PhaseDisabled = "disabled";
    public const string PhaseNoEligible = "no-eligible";
    public const string PhaseEligible = "eligible";
    private const long MaxSafeInteger = 9007199254740991L;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static AchievementClaimDecision Plan(
        JsonNode? syncValue,
        AchievementScanConfig? config,
        AchievementClaimPolicy? policy)
    {
        var report = AchievementScanPlanner.Scan(syncValue, config);
        var approved = policy?.ApprovedTaskIds is null
            ? new List<long>()
            : policy.ApprovedTaskIds.Distinct().OrderBy(id => id).ToList();
        if (policy is null || !policy.Enabled)
        {
            return new AchievementClaimDecision(
                ActionNone,
                PhaseDisabled,
                ["disabled"],
                approved.Count,
                report.Known,
                Array.Empty<long>(),
                0,
                null,
                null,
                null);
        }

        if (!report.Known)
        {
            return new AchievementClaimDecision(
                ActionNone,
                PhasePreflightBlocked,
                report.Reasons,
                approved.Count,
                false,
                Array.Empty<long>(),
                0,
                null,
                null,
                null);
        }

        var reasons = new List<string>();
        if (policy.ApprovedTaskIds is null || approved.Count == 0)
        {
            reasons.Add("whitelist-config-missing");
        }

        var additionalExcluded = policy.AdditionalExcludedGroups ?? Array.Empty<long>();
        foreach (var id in approved)
        {
            var task = config!.Tasks.FirstOrDefault(item => item.Id == id);
            if (task is null)
            {
                AddReason(reasons, "whitelist-config-missing");
                continue;
            }

            if (AchievementScanPlanner.ExcludedGroups.Contains(task.Group) || additionalExcluded.Contains(task.Group))
            {
                AddReason(reasons, "whitelist-excluded-task");
            }
        }

        if (reasons.Count > 0)
        {
            return new AchievementClaimDecision(
                ActionNone,
                PhasePreflightBlocked,
                reasons,
                approved.Count,
                true,
                Array.Empty<long>(),
                0,
                null,
                null,
                null);
        }

        var approvedSet = approved.ToHashSet();
        var intersected = report.EligibleTaskIds
            .Where(id => approvedSet.Contains(id) && !additionalExcluded.Contains(id / 10000))
            .OrderBy(id => id)
            .ToList();
        var eligible = new List<long>();
        foreach (var id in intersected)
        {
            var count = TryReadRecvCount(syncValue, id / 10000);
            if (count is null)
            {
                AddReason(reasons, "achievement-claim-before-invalid");
                return new AchievementClaimDecision(
                    ActionNone,
                    PhasePreflightBlocked,
                    reasons,
                    approved.Count,
                    true,
                    Array.Empty<long>(),
                    0,
                    null,
                    null,
                    null);
            }

            if (count == 0)
            {
                eligible.Add(id);
            }
        }

        if (eligible.Count == 0)
        {
            if (intersected.Count > 0)
            {
                AddReason(reasons, "whitelist-already-claimed");
            }

            return new AchievementClaimDecision(
                ActionNone,
                PhaseNoEligible,
                reasons,
                approved.Count,
                true,
                Array.Empty<long>(),
                0,
                null,
                null,
                null);
        }

        var selected = eligible[0];
        var selectedGroup = selected / 10000;
        var before = TryReadRecvCount(syncValue, selectedGroup);
        if (before != 0)
        {
            AddReason(reasons, "achievement-claim-before-invalid");
            return new AchievementClaimDecision(
                ActionNone,
                PhasePreflightBlocked,
                reasons,
                approved.Count,
                true,
                Array.Empty<long>(),
                0,
                null,
                null,
                null);
        }

        return new AchievementClaimDecision(
            ActionRecv,
            PhaseEligible,
            reasons,
            approved.Count,
            true,
            eligible,
            eligible.Count,
            selected,
            selectedGroup,
            before);
    }

    /// <summary>
    /// Only a decoded response carrying the same group's recvMap count exactly before+1 confirms.
    /// Business errors reject; missing/invalid/new-count-not-plus-one leaves delivery unknown.
    /// </summary>
    public static AchievementClaimResponseEvidence SummarizeResponse(
        string? errorMessage,
        JsonNode? value,
        long taskId,
        long? beforeRecvCount)
    {
        if (!string.IsNullOrEmpty(errorMessage))
        {
            return new AchievementClaimResponseEvidence(true, false, null, false);
        }

        var map = value is JsonObject root
            && root["taskTot"] is JsonObject taskTot
            && taskTot["ach"] is JsonObject ach
                ? ach["recvMap"] as JsonObject
                : null;
        if (map is null)
        {
            return new AchievementClaimResponseEvidence(false, false, null, false);
        }

        long? after = null;
        var groupKey = (taskId / 10000).ToString(Invariant);
        if (map.TryGetPropertyValue(groupKey, out var raw) && TryReadNonNegativeSafeInteger(raw, out var parsed))
        {
            after = parsed;
        }

        var confirmed = after is not null
            && beforeRecvCount is >= 0 and <= MaxSafeInteger
            && after.Value == beforeRecvCount.Value + 1;
        return new AchievementClaimResponseEvidence(false, true, after, confirmed);
    }

    private static long? TryReadRecvCount(JsonNode? syncValue, long group)
    {
        if (syncValue is not JsonObject root
            || root["taskTot"] is not JsonObject taskTot
            || taskTot["ach"] is not JsonObject ach
            || ach["recvMap"] is not JsonObject map
            || !map.TryGetPropertyValue(group.ToString(Invariant), out var raw)
            || !TryReadNonNegativeSafeInteger(raw, out var count))
        {
            return null;
        }

        return count;
    }

    private static bool TryReadNonNegativeSafeInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is null || node.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        if (!double.TryParse(node.ToJsonString(), NumberStyles.Float, Invariant, out var numeric)
            || !double.IsFinite(numeric)
            || numeric < 0
            || numeric > MaxSafeInteger
            || numeric != Math.Truncate(numeric))
        {
            return false;
        }

        value = (long)numeric;
        return true;
    }

    private static void AddReason(List<string> reasons, string reason)
    {
        if (!reasons.Contains(reason))
        {
            reasons.Add(reason);
        }
    }
}
