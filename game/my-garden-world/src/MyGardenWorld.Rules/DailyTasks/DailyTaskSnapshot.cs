using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.DailyTasks;

/// <summary>Per-task truth fields captured from taskTot.dly.taskMap. Invalid entries stay visible but never become candidates.</summary>
public sealed record DailyTaskMapEntry(long Id, double? TargetCount, long? TaskId, long? Status, string? Error);

/// <summary>Strict canonical sync projection under taskTot.dly; old wrapper aliases are intentionally not accepted.</summary>
public sealed record DailyTaskSnapshot(
    IReadOnlyDictionary<long, DailyTaskMapEntry> TaskMap,
    IReadOnlyDictionary<long, double> Progress,
    IReadOnlySet<long> RecvMapKeys,
    double? StateScore,
    long RefreshUnixMs);

/// <summary>Reads only the documented canonical taskTot.dly shape and never substitutes defaults for malformed shared maps.</summary>
public static class DailyTaskSnapshotReader
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static bool TryRead(JsonNode? syncValue, out DailyTaskSnapshot snapshot, out string? error)
    {
        snapshot = null!;
        error = null;
        if (syncValue is not JsonObject root
            || root["taskTot"] is not JsonObject taskTot
            || taskTot["dly"] is not JsonObject dly
            || dly["taskMap"] is not JsonObject taskMap
            || dly["progress"] is not JsonObject progress
            || dly["recvMap"] is not JsonObject recvMap)
        {
            error = "daily-task-ledger-incomplete";
            return false;
        }

        var entries = new Dictionary<long, DailyTaskMapEntry>();
        foreach (var pair in taskMap)
        {
            if (!TryPositiveKey(pair.Key, out var id) || entries.ContainsKey(id))
            {
                error = "daily-task-taskmap-invalid";
                return false;
            }

            entries.Add(id, ReadEntry(id, pair.Value));
        }

        var progressMap = new Dictionary<long, double>();
        foreach (var pair in progress)
        {
            if (!TryPositiveKey(pair.Key, out var type)
                || pair.Value is not JsonValue jsonValue
                || !DailyTaskJsonNumbers.TryReal(jsonValue, out var value)
                || !double.IsFinite(value) || value < 0 || value > MaxSafeInteger
                || !progressMap.TryAdd(type, value))
            {
                error = "daily-task-progress-invalid";
                return false;
            }
        }

        var claimed = new HashSet<long>();
        foreach (var pair in recvMap)
        {
            if (!TryPositiveKey(pair.Key, out var key) || !claimed.Add(key))
            {
                error = "daily-task-recvmaps-invalid";
                return false;
            }
        }

        double? score = null;
        if (dly.TryGetPropertyValue("score", out var scoreNode) && scoreNode is not null)
        {
            if (scoreNode is not JsonValue scoreValue
                || !DailyTaskJsonNumbers.TryReal(scoreValue, out var parsedScore)
                || !double.IsFinite(parsedScore) || parsedScore < 0 || parsedScore > MaxSafeInteger)
            {
                error = "daily-task-score-invalid";
                return false;
            }

            score = parsedScore;
        }

        if (!TryReadRefresh(dly["uTime"], out var refreshMs))
        {
            error = "daily-task-refresh-invalid";
            return false;
        }

        snapshot = new DailyTaskSnapshot(entries, progressMap, claimed, score, refreshMs);
        return true;
    }

    private static DailyTaskMapEntry ReadEntry(long id, JsonNode? node)
    {
        if (node is not JsonObject entry)
        {
            return new DailyTaskMapEntry(id, null, null, null, "daily-task-entry-invalid");
        }

        if (entry["targetCnt"] is not JsonValue targetValue
            || !DailyTaskJsonNumbers.TryReal(targetValue, out var target)
            || !double.IsFinite(target) || target <= 0 || target > MaxSafeInteger)
        {
            return new DailyTaskMapEntry(id, null, null, null, "daily-task-target-invalid");
        }

        long? taskId = null;
        if (entry.TryGetPropertyValue("taskId", out var taskIdNode) && taskIdNode is not null)
        {
            if (taskIdNode is not JsonValue taskIdValue
                || !DailyTaskJsonNumbers.TryIntegral(taskIdValue, out var parsedTaskId)
                || parsedTaskId <= 0 || parsedTaskId > MaxSafeInteger)
            {
                return new DailyTaskMapEntry(id, target, null, null, "daily-task-taskid-invalid");
            }

            if (parsedTaskId != id)
            {
                return new DailyTaskMapEntry(id, target, parsedTaskId, null, "daily-task-taskid-mismatch");
            }

            taskId = parsedTaskId;
        }

        long? status = null;
        if (entry.TryGetPropertyValue("status", out var statusNode) && statusNode is not null)
        {
            if (statusNode is not JsonValue statusValue
                || !DailyTaskJsonNumbers.TryIntegral(statusValue, out var parsedStatus)
                || parsedStatus is < 1 or > 3)
            {
                return new DailyTaskMapEntry(id, target, taskId, null, "daily-task-status-invalid");
            }

            status = parsedStatus;
        }

        return new DailyTaskMapEntry(id, target, taskId, status, null);
    }

    private static bool TryReadRefresh(JsonNode? node, out long milliseconds)
    {
        milliseconds = 0;
        if (node is JsonValue value)
        {
            if (!DailyTaskJsonNumbers.TryReal(value, out var number)
                || !double.IsFinite(number) || number <= 0 || number > 253_402_300_799_999)
            {
                return false;
            }

            var ms = number < 1_000_000_000_000 ? number * 1000 : number;
            if (!double.IsFinite(ms) || ms < 1 || ms > 253_402_300_799_999 || Math.Truncate(ms) != ms)
            {
                return false;
            }

            milliseconds = (long)ms;
            return true;
        }

        if (node is JsonValue textValue
            && textValue.TryGetValue<string>(out var text)
            && (text.EndsWith('Z') || text.Contains('+') || text.LastIndexOf('-') > 9)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            milliseconds = parsed.ToUnixTimeMilliseconds();
            return milliseconds > 0 && milliseconds <= 253_402_300_799_999;
        }

        return false;
    }

    private static bool TryPositiveKey(string key, out long value)
    {
        return long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value > 0
            && value <= MaxSafeInteger
            && string.Equals(key, value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
