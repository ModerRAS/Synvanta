using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>
/// Whole-snapshot schema for taskTot.dly. Per-task malformed entries are removed before projection;
/// malformed shared maps never become engine state.
/// </summary>
public sealed class DailyTaskGameSchema : IGameStateSchema
{
    private static readonly string[] Names = ["taskMap", "progress", "recvMap", "score", "uTime"];

    public StateSchemaRef Schema => DailyTaskGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !DailyTaskGameStateMapper.TryDecode(state, out _))
        {
            validationMessage = "The daily task snapshot is missing, uses another schema, or contains malformed fields.";
            return false;
        }

        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        validationMessage = "The daily task projection accepts validated whole snapshots only.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "The daily task projection accepts whole snapshots only; deltas are not supported.";
        return false;
    }

    internal static string[] FieldNames => Names;
}

/// <summary>Maps sanitized canonical daily task snapshots to engine state and back for pure rule evaluation.</summary>
public static class DailyTaskGameStateMapper
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static bool TryFromSync(JsonNode? syncValue, out DailyTaskSnapshot snapshot)
    {
        snapshot = null!;
        if (!DailyTaskSnapshotReader.TryRead(syncValue, out var parsed, out _))
        {
            return false;
        }

        var valid = new Dictionary<long, DailyTaskMapEntry>();
        foreach (var entry in parsed.TaskMap.Values)
        {
            if (entry.Error is null)
            {
                valid.Add(entry.Id, entry);
            }
        }

        snapshot = parsed with { TaskMap = valid };
        return true;
    }

    public static GameState ToGameState(DailyTaskSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var taskMap = new ObjectValue(snapshot.TaskMap.Values.OrderBy(static entry => entry.Id).Select(static entry =>
        {
            if (entry.Error is not null || entry.TargetCount is not { } target)
            {
                throw new ArgumentException("Only validated task-map entries can be projected to engine state.", nameof(snapshot));
            }

            return new DomainField(entry.Id.ToString(CultureInfo.InvariantCulture), new ObjectValue([
                new DomainField("targetCnt", new DecimalValue((decimal)target)),
                new DomainField("taskId", entry.TaskId is { } taskId ? new IntegerValue(taskId) : new NullValue()),
                new DomainField("status", entry.Status is { } status ? new IntegerValue(status) : new NullValue()),
            ]));
        }).ToArray());
        var progress = new ObjectValue(snapshot.Progress.OrderBy(static pair => pair.Key).Select(static pair =>
            new DomainField(pair.Key.ToString(CultureInfo.InvariantCulture), new DecimalValue((decimal)pair.Value))).ToArray());
        var recvMap = new ObjectValue(snapshot.RecvMapKeys.Order().Select(static key =>
            new DomainField(key.ToString(CultureInfo.InvariantCulture), new BoolValue(true))).ToArray());
        var fields = new List<DomainField>
        {
            new("taskMap", taskMap),
            new("progress", progress),
            new("recvMap", recvMap),
            new("score", snapshot.StateScore is { } score ? new DecimalValue((decimal)score) : new NullValue()),
            new("uTime", new IntegerValue(snapshot.RefreshUnixMs)),
        };
        return new GameState(DailyTaskGameContracts.StateSchema, new ObjectValue(fields));
    }

    public static bool TryToSnapshot(GameState? state, out DailyTaskSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null || state.Schema != DailyTaskGameContracts.StateSchema || !TryDecode(state, out snapshot))
        {
            return false;
        }

        return true;
    }

    internal static bool TryDecode(GameState state, out DailyTaskSnapshot snapshot)
    {
        snapshot = null!;
        if (state.Root is not ObjectValue root || root.Fields.Count != DailyTaskGameSchema.FieldNames.Length)
        {
            return false;
        }

        foreach (var name in DailyTaskGameSchema.FieldNames)
        {
            if (root.Fields.Count(field => field.Name == name) != 1)
            {
                return false;
            }
        }

        if (root.Fields.Single(field => field.Name == "taskMap").Value is not ObjectValue taskMap
            || root.Fields.Single(field => field.Name == "progress").Value is not ObjectValue progress
            || root.Fields.Single(field => field.Name == "recvMap").Value is not ObjectValue recvMap
            || root.Fields.Single(field => field.Name == "score").Value is not { } scoreValue
            || root.Fields.Single(field => field.Name == "uTime").Value is not IntegerValue { Value: > 0 and <= 253_402_300_799_999 } refresh)
        {
            return false;
        }

        var entries = new Dictionary<long, DailyTaskMapEntry>();
        foreach (var field in taskMap.Fields)
        {
            if (!TryPositiveKey(field.Name, out var id)
                || field.Value is not ObjectValue entry
                || entry.Fields.Count != 3)
            {
                return false;
            }

            var targetFields = entry.Fields.Where(item => item.Name == "targetCnt").ToArray();
            var idFields = entry.Fields.Where(item => item.Name == "taskId").ToArray();
            var statusFields = entry.Fields.Where(item => item.Name == "status").ToArray();
            if (targetFields.Length != 1 || idFields.Length != 1 || statusFields.Length != 1
                || targetFields[0].Value is not DecimalValue { Value: > 0 and <= MaxSafeInteger } target)
            {
                return false;
            }

            long? taskId = null;
            if (idFields[0].Value is IntegerValue { Value: > 0 and <= MaxSafeInteger } idValue && idValue.Value == id)
            {
                taskId = idValue.Value;
            }
            else if (idFields[0].Value is not NullValue)
            {
                return false;
            }

            long? status = null;
            if (statusFields[0].Value is IntegerValue { Value: >= 1 and <= 3 } statusValue)
            {
                status = statusValue.Value;
            }
            else if (statusFields[0].Value is not NullValue)
            {
                return false;
            }

            if (!entries.TryAdd(id, new DailyTaskMapEntry(id, (double)target.Value, taskId, status, null)))
            {
                return false;
            }
        }

        var progressMap = new Dictionary<long, double>();
        foreach (var field in progress.Fields)
        {
            if (!TryPositiveKey(field.Name, out var type)
                || field.Value is not DecimalValue { Value: >= 0 and <= MaxSafeInteger } value
                || !progressMap.TryAdd(type, (double)value.Value))
            {
                return false;
            }
        }

        var claimed = new HashSet<long>();
        foreach (var field in recvMap.Fields)
        {
            if (!TryPositiveKey(field.Name, out var key) || field.Value is not BoolValue { Value: true } || !claimed.Add(key))
            {
                return false;
            }
        }

        double? score = null;
        if (scoreValue is DecimalValue { Value: >= 0 and <= MaxSafeInteger } parsedScore)
        {
            score = (double)parsedScore.Value;
        }
        else if (scoreValue is not NullValue)
        {
            return false;
        }

        snapshot = new DailyTaskSnapshot(entries, progressMap, claimed, score, refresh.Value);
        return true;
    }

    public static JsonObject ToSyncValue(DailyTaskSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var taskMap = new JsonObject();
        foreach (var entry in snapshot.TaskMap.Values.OrderBy(static entry => entry.Id))
        {
            if (entry.Error is not null || entry.TargetCount is not { } target)
            {
                throw new ArgumentException("Only validated task-map entries can be serialized as a sync snapshot.", nameof(snapshot));
            }

            var value = new JsonObject { ["targetCnt"] = target };
            if (entry.TaskId is { } taskId)
            {
                value["taskId"] = taskId;
            }

            if (entry.Status is { } status)
            {
                value["status"] = status;
            }

            taskMap[entry.Id.ToString(CultureInfo.InvariantCulture)] = value;
        }

        var progress = new JsonObject();
        foreach (var pair in snapshot.Progress.OrderBy(static pair => pair.Key))
        {
            progress[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
        }

        var recvMap = new JsonObject();
        foreach (var key in snapshot.RecvMapKeys.Order())
        {
            recvMap[key.ToString(CultureInfo.InvariantCulture)] = true;
        }

        var dly = new JsonObject
        {
            ["taskMap"] = taskMap,
            ["progress"] = progress,
            ["recvMap"] = recvMap,
            ["uTime"] = snapshot.RefreshUnixMs,
        };
        if (snapshot.StateScore is { } score)
        {
            dly["score"] = score;
        }

        return new JsonObject { ["taskTot"] = new JsonObject { ["dly"] = dly } };
    }

    private static bool TryPositiveKey(string key, out long value)
    {
        return long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value > 0 && value <= MaxSafeInteger
            && string.Equals(key, value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
