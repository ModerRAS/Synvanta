using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.Achievements;

public sealed record AchievementTask(long Id, long Group, double Value);

/// <summary>
/// Read-only achievement configuration parsed from c_task_ach. Available=false carries one of the legacy
/// error tokens so operators can distinguish bad classifications, values, duplicates and gaps.
/// </summary>
public sealed record AchievementScanConfig(
    bool Available,
    string? Error,
    int TaskCount,
    int GroupCount,
    IReadOnlyList<AchievementTask> Tasks,
    IReadOnlyList<long> GroupIds)
{
    public static AchievementScanConfig Empty(string error) =>
        new(false, error, 0, 0, Array.Empty<AchievementTask>(), Array.Empty<long>());
}

/// <summary>Pure parser for c_task_ach decoded rows. It does not read files or perform writes.</summary>
public static class AchievementScanConfigReader
{
    public const string TableName = "c_task_ach";
    private const double MaxSafeInteger = 9007199254740991d;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static AchievementScanConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null)
            {
                return AchievementScanConfig.Empty("config-table-missing");
            }

            var rows = GameDataTableDecoder.DecodeRows(table, TableName);
            return Create(rows);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return AchievementScanConfig.Empty("config-read-failed");
        }
    }

    public static AchievementScanConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var meta = rows.FirstOrDefault(row => IsStrictNumber(row["id"], -1));
        if (meta?["$classifications"] is not JsonArray classifications
            || classifications.Count == 0
            || classifications.Any(item => item is not JsonArray))
        {
            return AchievementScanConfig.Empty("config-classifications-invalid");
        }

        var groupIds = new List<long>();
        foreach (var table in classifications.Cast<JsonArray>())
        {
            foreach (var raw in table)
            {
                if (!TryReadLooseNumber(raw, out var numeric)
                    || !IsSafeInteger(numeric)
                    || numeric <= 0)
                {
                    return AchievementScanConfig.Empty("config-classifications-invalid");
                }

                var group = (long)numeric;
                if (!groupIds.Contains(group))
                {
                    groupIds.Add(group);
                }
            }
        }

        if (groupIds.Count == 0)
        {
            return AchievementScanConfig.Empty("config-classifications-invalid");
        }

        var tasks = new List<AchievementTask>();
        var seenIds = new HashSet<long>();
        foreach (var row in rows)
        {
            if (!TryReadNonNegativeSafeInteger(row["id"], out var id) || id <= 0)
            {
                continue;
            }

            if (!seenIds.Add(id))
            {
                return AchievementScanConfig.Empty("config-task-duplicate");
            }

            var group = id / 10000;
            if (!groupIds.Contains(group))
            {
                return AchievementScanConfig.Empty("config-task-group-unknown");
            }

            if (!TryReadStrictNumber(row["value"], out var value) || value < 0)
            {
                return AchievementScanConfig.Empty("config-value-invalid");
            }

            tasks.Add(new AchievementTask(id, group, value));
        }

        foreach (var group in groupIds)
        {
            var groupTasks = tasks.Where(task => task.Group == group).OrderBy(task => task.Id).ToList();
            if (groupTasks.Count == 0)
            {
                return AchievementScanConfig.Empty("config-task-missing");
            }

            for (var index = 0; index < groupTasks.Count; index++)
            {
                if (groupTasks[index].Id != group * 10000 + index + 1)
                {
                    return AchievementScanConfig.Empty("config-task-sequence-invalid");
                }
            }
        }

        if (tasks.Count == 0)
        {
            return AchievementScanConfig.Empty("config-task-missing");
        }

        return new AchievementScanConfig(true, null, tasks.Count, groupIds.Count, tasks, groupIds);
    }

    private static bool IsStrictNumber(JsonNode? node, double expected) =>
        TryReadStrictNumber(node, out var value) && value == expected;

    private static bool TryReadStrictNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is null || node.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        return double.TryParse(node.ToJsonString(), NumberStyles.Float, Invariant, out value) && double.IsFinite(value);
    }

    private static bool TryReadLooseNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is null)
        {
            return true;
        }

        switch (node.GetValueKind())
        {
            case JsonValueKind.Number:
                return TryReadStrictNumber(node, out value);
            case JsonValueKind.True:
                value = 1;
                return true;
            case JsonValueKind.False:
                value = 0;
                return true;
            case JsonValueKind.String:
                var text = node.GetValue<string>().Trim();
                if (text.Length == 0)
                {
                    value = 0;
                    return true;
                }

                return double.TryParse(text, NumberStyles.Float, Invariant, out value) && double.IsFinite(value);
            case JsonValueKind.Array:
                value = node.AsArray().Count == 0 ? 0 : double.NaN;
                return double.IsFinite(value);
            default:
                return false;
        }
    }

    private static bool TryReadNonNegativeSafeInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (!TryReadStrictNumber(node, out var numeric)
            || numeric < 0
            || numeric > MaxSafeInteger
            || numeric != Math.Truncate(numeric))
        {
            return false;
        }

        value = (long)numeric;
        return true;
    }

    private static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && value == Math.Truncate(value) && Math.Abs(value) <= MaxSafeInteger;
}

/// <summary>Read-only achievement scan report. It never represents an action dispatch or reward confirmation.</summary>
public sealed record AchievementScanReport(
    string Step,
    bool ScanOnly,
    bool RequestAttempted,
    string Phase,
    IReadOnlyList<string> Reasons,
    bool SyncValid,
    bool ConfigAvailable,
    bool LedgerPresent,
    bool Known,
    int? TaskCount,
    int? GroupCount,
    int? ProgressKeyCount,
    int? RecvMapKeyCount,
    long? ClaimedTaskCount,
    long? UnclaimedTaskCount,
    int? ClaimedGroupCount,
    int? EligibleCount,
    IReadOnlyList<long> EligibleTaskIds,
    int? ExcludedCount,
    IReadOnlyList<long> ExcludedTaskIds,
    int? ProgressSeenGroupCount,
    int? RecvMapSeenGroupCount);

/// <summary>
/// Pure scan planner porting the legacy chain semantics with the new fail-closed rule: a missing
/// progress[group] or recvMap[group] property is unknown, not an implicit zero. It emits scan data only.
/// </summary>
public static class AchievementScanPlanner
{
    public const string StepName = "achievementOnlyScan";
    public const string ObservedPhase = "scan-observed";
    public const string BlockedPhase = "scan-blocked";
    public static readonly IReadOnlyList<long> ExcludedGroups = new long[] { 4, 10, 14, 15, 16 };

    public static AchievementScanReport Scan(JsonNode? syncValue, AchievementScanConfig? config)
    {
        var reasons = new List<string>();
        void AddReason(string reason)
        {
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        var syncValid = syncValue is JsonObject syncObject;
        JsonObject? ledger = null;
        if (syncValid)
        {
            var sync = (JsonObject)syncValue!;
            if (sync["taskTot"] is JsonObject taskTot && taskTot["ach"] is JsonObject ach)
            {
                ledger = ach;
            }
        }

        var ledgerPresent = ledger is not null;
        var scanConfig = config is { Available: true } ? config : null;
        if (!syncValid)
        {
            AddReason("sync-invalid");
        }
        else if (!ledgerPresent)
        {
            AddReason("achievement-ledger-missing");
        }

        if (scanConfig is null)
        {
            AddReason("config-unavailable");
        }

        var ledgerValid = ledgerPresent;
        JsonObject? progress = null;
        JsonObject? recvMap = null;
        if (ledger is not null)
        {
            progress = ledger["progress"] as JsonObject;
            recvMap = ledger["recvMap"] as JsonObject;
            if (progress is null)
            {
                ledgerValid = false;
                AddReason("achievement-progress-invalid");
            }

            if (recvMap is null)
            {
                ledgerValid = false;
                AddReason("achievement-recv-map-invalid");
            }
        }

        if (ledgerValid && progress is not null && recvMap is not null)
        {
            if (!AllNonNegativeSafeIntegers(progress))
            {
                ledgerValid = false;
                AddReason("achievement-progress-invalid");
            }

            if (!AllNonNegativeSafeIntegers(recvMap))
            {
                ledgerValid = false;
                AddReason("achievement-recv-map-invalid");
            }
        }

        long? claimedTaskCount = null;
        int? claimedGroupCount = null;
        var eligibleTaskIds = new List<long>();
        var excludedTaskIds = new List<long>();
        int? progressSeenGroupCount = null;
        int? recvMapSeenGroupCount = null;

        if (ledgerValid && ledger is not null && progress is not null && recvMap is not null && scanConfig is not null)
        {
            var claimed = new List<long>();
            var claimedGroups = 0;
            var progressSeen = 0;
            var recvSeen = 0;
            foreach (var group in scanConfig.GroupIds)
            {
                var groupTasks = scanConfig.Tasks.Where(task => task.Group == group).OrderBy(task => task.Id).ToList();
                var key = group.ToString(CultureInfo.InvariantCulture);
                var hasProgress = progress.ContainsKey(key);
                var hasRecv = recvMap.ContainsKey(key);
                if (!hasProgress)
                {
                    AddReason("achievement-progress-group-missing");
                }

                if (!hasRecv)
                {
                    AddReason("achievement-recv-map-group-missing");
                }

                if (!hasProgress || !hasRecv)
                {
                    ledgerValid = false;
                    break;
                }

                progressSeen++;
                recvSeen++;
                if (!TryReadNonNegativeSafeInteger(recvMap[key], out var recvCount)
                    || recvCount > groupTasks.Count
                    || !TryReadNonNegativeSafeInteger(progress[key], out var progressCount))
                {
                    ledgerValid = false;
                    AddReason("achievement-claimed-count-invalid");
                    break;
                }

                claimed.Add(recvCount);
                if (recvCount == groupTasks.Count)
                {
                    claimedGroups++;
                    continue;
                }

                var nextId = 10000 * group + recvCount + 1;
                var nextTask = scanConfig.Tasks.FirstOrDefault(task => task.Id == nextId);
                if (nextTask is null)
                {
                    ledgerValid = false;
                    AddReason("achievement-next-task-missing");
                    break;
                }

                if (progressCount >= nextTask.Value)
                {
                    if (ExcludedGroups.Contains(group))
                    {
                        excludedTaskIds.Add(nextTask.Id);
                    }
                    else
                    {
                        eligibleTaskIds.Add(nextTask.Id);
                    }
                }
            }

            if (ledgerValid)
            {
                claimedTaskCount = claimed.Sum();
                claimedGroupCount = claimedGroups;
                eligibleTaskIds.Sort();
                excludedTaskIds.Sort();
                progressSeenGroupCount = progressSeen;
                recvMapSeenGroupCount = recvSeen;
            }
        }

        var known = syncValid && ledgerPresent && ledgerValid && scanConfig is not null;
        return new AchievementScanReport(
            StepName,
            ScanOnly: true,
            RequestAttempted: false,
            Phase: known ? ObservedPhase : BlockedPhase,
            reasons,
            syncValid,
            ConfigAvailable: scanConfig is not null,
            ledgerPresent,
            known,
            scanConfig?.TaskCount,
            scanConfig?.GroupCount,
            progress?.Count,
            recvMap?.Count,
            known ? claimedTaskCount : null,
            known && scanConfig is not null && claimedTaskCount is not null ? scanConfig.TaskCount - claimedTaskCount.Value : null,
            known ? claimedGroupCount : null,
            known ? eligibleTaskIds.Count : null,
            known ? eligibleTaskIds : Array.Empty<long>(),
            known ? excludedTaskIds.Count : null,
            known ? excludedTaskIds : Array.Empty<long>(),
            known ? progressSeenGroupCount : null,
            known ? recvMapSeenGroupCount : null);
    }

    private static bool AllNonNegativeSafeIntegers(JsonObject map) =>
        map.All(pair => TryReadNonNegativeSafeInteger(pair.Value, out _));

    private static bool TryReadNonNegativeSafeInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is null || node.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        if (!double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric)
            || !double.IsFinite(numeric)
            || numeric < 0
            || numeric > 9007199254740991d
            || numeric != Math.Truncate(numeric))
        {
            return false;
        }

        value = (long)numeric;
        return true;
    }
}
