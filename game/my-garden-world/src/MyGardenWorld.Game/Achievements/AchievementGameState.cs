using System.Globalization;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Immutable achievement maps observed in one complete sync projection.</summary>
public sealed record AchievementSnapshot(
    IReadOnlyDictionary<long, long> Progress,
    IReadOnlyDictionary<long, long> RecvMap);

/// <summary>Strict two-field schema. Missing, malformed, or partial maps never become trusted state.</summary>
public sealed class AchievementGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => AchievementGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || state.Root is not ObjectValue root)
        {
            validationMessage = "The achievement snapshot is missing or uses a different schema.";
            return false;
        }

        if (root.Fields.Count != 2
            || !TryGetField(root.Fields, AchievementStateFields.Progress, out var progress)
            || !TryGetField(root.Fields, AchievementStateFields.RecvMap, out var recvMap)
            || !TryReadObjectMap(progress, out _)
            || !TryReadObjectMap(recvMap, out _))
        {
            validationMessage = "The achievement snapshot must contain exactly two valid group-number maps.";
            return false;
        }

        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        if (path is not null
            && path.Segments.Count == 1
            && path.Segments[0] is FieldSegment field
            && field.Name is AchievementStateFields.Progress or AchievementStateFields.RecvMap
            && TryReadObjectMap(value, out _))
        {
            validationMessage = null;
            return true;
        }

        validationMessage = "Only valid achievement progress or recvMap group-number maps are accepted.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "The achievement projection accepts whole snapshots only; deltas are not supported.";
        return false;
    }

    private static bool TryGetField(IReadOnlyList<DomainField> fields, string name, out DomainValue? value)
    {
        value = null;
        var matches = fields.Where(field => field.Name == name).ToArray();
        if (matches.Length != 1)
        {
            return false;
        }

        value = matches[0].Value;
        return true;
    }

    internal static bool TryReadObjectMap(DomainValue? value, out IReadOnlyDictionary<long, long> map)
    {
        var result = new SortedDictionary<long, long>();
        map = result;
        if (value is not ObjectValue obj)
        {
            return false;
        }

        foreach (var field in obj.Fields)
        {
            if (!TryParseGroup(field.Name, out var group)
                || field.Value is not IntegerValue integer
                || integer.Value < 0
                || integer.Value > AchievementGameContracts.MaxSafeInteger
                || !result.TryAdd(group, integer.Value))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryParseGroup(string text, out long group)
    {
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out group)
            && group > 0
            && group <= AchievementGameContracts.MaxSafeInteger / 10_000
            && string.Equals(text, group.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}

/// <summary>Converts only the two whitelisted taskTot.ach maps between JSON and engine state.</summary>
public static class AchievementGameStateMapper
{
    public static bool TryFromSync(JsonNode? syncValue, out AchievementSnapshot snapshot)
    {
        snapshot = null!;
        if (syncValue is not JsonObject root
            || root["taskTot"] is not JsonObject taskTot
            || taskTot["ach"] is not JsonObject ach
            || !TryReadJsonMap(ach[AchievementStateFields.Progress], out var progress)
            || !TryReadJsonMap(ach[AchievementStateFields.RecvMap], out var recvMap))
        {
            return false;
        }

        snapshot = new AchievementSnapshot(progress, recvMap);
        return true;
    }

    public static GameState ToGameState(AchievementSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new GameState(
            AchievementGameContracts.StateSchema,
            new ObjectValue([
                new DomainField(AchievementStateFields.Progress, ToObjectValue(snapshot.Progress)),
                new DomainField(AchievementStateFields.RecvMap, ToObjectValue(snapshot.RecvMap)),
            ]));
    }

    public static bool TryToSnapshot(GameState? state, out AchievementSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null
            || state.Root is not ObjectValue root
            || !new AchievementGameSchema().TryValidateSnapshot(state, out _)
            || !TryFind(root.Fields, AchievementStateFields.Progress, out var progress)
            || !TryFind(root.Fields, AchievementStateFields.RecvMap, out var recvMap)
            || !AchievementGameSchema.TryReadObjectMap(progress, out var progressMap)
            || !AchievementGameSchema.TryReadObjectMap(recvMap, out var recvMapMap))
        {
            return false;
        }

        snapshot = new AchievementSnapshot(progressMap, recvMapMap);
        return true;
    }

    public static JsonObject ToSyncValue(AchievementSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new JsonObject
        {
            ["taskTot"] = new JsonObject
            {
                ["ach"] = new JsonObject
                {
                    [AchievementStateFields.Progress] = ToJsonObject(snapshot.Progress),
                    [AchievementStateFields.RecvMap] = ToJsonObject(snapshot.RecvMap),
                },
            },
        };
    }

    private static bool TryReadJsonMap(JsonNode? node, out IReadOnlyDictionary<long, long> map)
    {
        var result = new SortedDictionary<long, long>();
        map = result;
        if (node is not JsonObject obj)
        {
            return false;
        }

        foreach (var pair in obj)
        {
            if (!AchievementGameSchema.TryParseGroup(pair.Key, out var group)
                || pair.Value is not JsonValue jsonValue
                || !jsonValue.TryGetValue<long>(out var value)
                || value < 0
                || value > AchievementGameContracts.MaxSafeInteger)
            {
                return false;
            }

            result.Add(group, value);
        }

        return true;
    }

    private static ObjectValue ToObjectValue(IReadOnlyDictionary<long, long> map)
    {
        return new ObjectValue(map.OrderBy(static pair => pair.Key).Select(static pair =>
            new DomainField(pair.Key.ToString(CultureInfo.InvariantCulture), new IntegerValue(pair.Value))).ToArray());
    }

    private static JsonObject ToJsonObject(IReadOnlyDictionary<long, long> map)
    {
        var result = new JsonObject();
        foreach (var pair in map.OrderBy(static pair => pair.Key))
        {
            result[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
        }

        return result;
    }

    private static bool TryFind(IReadOnlyList<DomainField> fields, string name, out DomainValue? value)
    {
        var matches = fields.Where(field => field.Name == name).ToArray();
        if (matches.Length != 1)
        {
            value = null;
            return false;
        }

        value = matches[0].Value;
        return true;
    }
}
