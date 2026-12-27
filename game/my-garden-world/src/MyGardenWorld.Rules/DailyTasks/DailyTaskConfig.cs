using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.DailyTasks;

public sealed record DailyTaskReward(long ItemId, double Count);

public sealed record DailyTaskDefinition(long Id, long Type, double Score, IReadOnlyList<DailyTaskReward> Rewards);

public sealed record DailyTaskScoreBox(int Index, double Target, long GiftId);

/// <summary>Read-only c_task_dly projection. Reward text is never used as identity or confirmation.</summary>
public sealed record DailyTaskStaticConfig(
    bool Available,
    string? Error,
    IReadOnlyList<DailyTaskDefinition> Tasks,
    IReadOnlyList<DailyTaskScoreBox> Boxes,
    IReadOnlyList<double> RefreshOffsets)
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static DailyTaskStaticConfig Empty(string error) =>
        new(false, error, Array.Empty<DailyTaskDefinition>(), Array.Empty<DailyTaskScoreBox>(), Array.Empty<double>());

    public DailyTaskDefinition? FindTask(long id) => Tasks.FirstOrDefault(task => task.Id == id);
}

/// <summary>Pure parser for decoded c_task_dly rows; skips only the real id=-1 metadata row.</summary>
public static class DailyTaskStaticConfigReader
{
    public const string TableName = "c_task_dly";

    public static DailyTaskStaticConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null)
            {
                return DailyTaskStaticConfig.Empty("config-table-missing");
            }

            var rows = GameDataTableDecoder.DecodeRows(table, TableName);
            return Create(rows);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return DailyTaskStaticConfig.Empty("config-read-failed");
        }
    }

    public static DailyTaskStaticConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var tasks = new List<DailyTaskDefinition>();
        var ids = new HashSet<long>();
        var boxes = new List<DailyTaskScoreBox>();
        var refreshOffsets = new List<double>();
        foreach (var row in rows)
        {
            if (row is null)
            {
                return DailyTaskStaticConfig.Empty("config-row-invalid");
            }

            if (!TryInteger(row, "id", out var id))
            {
                return DailyTaskStaticConfig.Empty("config-row-invalid");
            }

            if (id == -1)
            {
                if (row["$boxes"] is { } boxesNode && !TryReadBoxes(boxesNode, boxes))
                {
                    return DailyTaskStaticConfig.Empty("config-boxes-invalid");
                }

                if (row["$refreshTime"] is { } refreshNode && !TryReadRefresh(refreshNode, refreshOffsets))
                {
                    return DailyTaskStaticConfig.Empty("config-refresh-invalid");
                }

                continue;
            }

            if (id <= 0
                || !ids.Add(id)
                || !TryInteger(row, "type", out var type) || type <= 0
                || row["score"] is not JsonValue scoreValue
                || !DailyTaskJsonNumbers.TryReal(scoreValue, out var score)
                || !double.IsFinite(score) || score < 0 || score > 9_007_199_254_740_991
                || !TryRewards(row["rewards"], out var rewards))
            {
                return DailyTaskStaticConfig.Empty("config-row-invalid");
            }

            tasks.Add(new DailyTaskDefinition(id, type, score, rewards));
        }

        return tasks.Count == 0
            ? DailyTaskStaticConfig.Empty("daily-task-config-empty")
            : new DailyTaskStaticConfig(true, null, tasks.OrderBy(static task => task.Id).ToArray(),
                boxes.OrderBy(static box => box.Target).ThenBy(static box => box.Index).ToArray(), refreshOffsets);
    }

    private static bool TryReadBoxes(JsonNode node, List<DailyTaskScoreBox> boxes)
    {
        if (node is not JsonArray array)
        {
            return false;
        }

        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is not JsonArray row
                || row.Count < 2
                || row[0] is not JsonValue targetValue
                || !DailyTaskJsonNumbers.TryReal(targetValue, out var target)
                || !double.IsFinite(target) || target <= 0
                || row[1] is not JsonValue giftValue
                || !DailyTaskJsonNumbers.TryIntegral(giftValue, out var giftId)
                || giftId <= 0 || giftId > 9_007_199_254_740_991)
            {
                return false;
            }

            boxes.Add(new DailyTaskScoreBox(index, target, giftId));
        }

        return true;
    }

    private static bool TryReadRefresh(JsonNode node, List<double> offsets)
    {
        if (node is not JsonArray array)
        {
            return false;
        }

        foreach (var item in array)
        {
            if (item is not JsonValue value
                || !DailyTaskJsonNumbers.TryReal(value, out var offset)
                || !double.IsFinite(offset) || offset < 0 || offset > 86_400)
            {
                return false;
            }

            offsets.Add(offset);
        }

        return true;
    }

    private static bool TryRewards(JsonNode? node, out IReadOnlyList<DailyTaskReward> rewards)
    {
        rewards = Array.Empty<DailyTaskReward>();
        if (node is not JsonArray array || array.Count == 0)
        {
            return false;
        }

        var parsed = new List<DailyTaskReward>();
        foreach (var item in array)
        {
            if (item is not JsonArray row
                || row.Count < 2
                || row[0] is not JsonValue itemValue
                || !DailyTaskJsonNumbers.TryIntegral(itemValue, out var itemId)
                || itemId <= 0 || itemId > 9_007_199_254_740_991
                || row[1] is not JsonValue countValue
                || !DailyTaskJsonNumbers.TryReal(countValue, out var count)
                || !double.IsFinite(count) || count <= 0 || count > 9_007_199_254_740_991)
            {
                return false;
            }

            parsed.Add(new DailyTaskReward(itemId, count));
        }

        rewards = parsed;
        return true;
    }

    private static bool TryInteger(JsonObject row, string name, out long value)
    {
        value = 0;
        return row[name] is JsonValue jsonValue
            && DailyTaskJsonNumbers.TryIntegral(jsonValue, out value)
            && value is >= -1 and <= 9_007_199_254_740_991;
    }
}

internal static class DailyTaskJsonNumbers
{
    public static bool TryReal(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number))
        {
            return true;
        }

        number = 0;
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

    public static bool TryIntegral(JsonValue value, out long number)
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
            || real < long.MinValue
            || real > long.MaxValue)
        {
            return false;
        }

        number = (long)real;
        return true;
    }
}
