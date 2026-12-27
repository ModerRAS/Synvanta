using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Collection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Collection;

public sealed record CollectionLineState(double Exp, IReadOnlyList<long> RecvIds);

/// <summary>All three supported lines from one complete trusted collection snapshot.</summary>
public sealed record CollectionSnapshot(IReadOnlyDictionary<long, CollectionLineState> Lines)
{
    public CollectionLineState Line(long type) => Lines[type];
}

/// <summary>Whole-snapshot schema for three typed lines; malformed entries and deltas are rejected.</summary>
public sealed class CollectionGameSchema : IGameStateSchema
{
    private const decimal MaxSafeInteger = 9_007_199_254_740_991m;

    public StateSchemaRef Schema => CollectionGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || state.Root is not ObjectValue root || root.Fields.Count != 3)
        {
            validationMessage = "The collection snapshot is missing or does not contain exactly three typed lines.";
            return false;
        }

        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var name = CollectionGameContracts.LineField(type);
            var matches = root.Fields.Where(field => field.Name == name).ToArray();
            if (matches.Length != 1 || !IsValidLine(matches[0].Value))
            {
                validationMessage = "A collection line is missing, duplicated, or malformed.";
                return false;
            }
        }

        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        if (path is not null
            && path.Segments.Count == 1
            && path.Segments[0] is FieldSegment field
            && CollectionStaticConfig.SupportedTypes.Any(type => CollectionGameContracts.LineField(type) == field.Name)
            && IsValidLine(value))
        {
            validationMessage = null;
            return true;
        }

        validationMessage = "Only a validated line11, line12, or line13 snapshot value is accepted.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "The collection projection accepts whole snapshots only; deltas are not supported.";
        return false;
    }

    internal static bool IsValidLine(DomainValue value)
    {
        if (value is not ObjectValue line || line.Fields.Count != 2)
        {
            return false;
        }

        var expFields = line.Fields.Where(field => field.Name == "exp").ToArray();
        var recvFields = line.Fields.Where(field => field.Name == "recvIds").ToArray();
        if (expFields.Length != 1
            || expFields[0].Value is not DecimalValue { Value: >= 0 and <= MaxSafeInteger }
            || recvFields.Length != 1
            || recvFields[0].Value is not ListValue recvIds)
        {
            return false;
        }

        long previous = 0;
        foreach (var item in recvIds.Items)
        {
            if (item is not IntegerValue { Value: > 0 and <= 9_007_199_254_740_991 } id || id.Value <= previous)
            {
                return false;
            }

            previous = id.Value;
        }

        return true;
    }
}

/// <summary>Converts the pure reader projection to engine state and back without losing which root was trusted.</summary>
public static class CollectionGameStateMapper
{
    public static bool TryFromSync(JsonNode? syncValue, out CollectionSnapshot snapshot)
    {
        snapshot = null!;
        var ledger = CollectionLedgerReader.ReadAll(syncValue);
        if (!ledger.Known)
        {
            return false;
        }

        var lines = new Dictionary<long, CollectionLineState>();
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var entry = ledger.Find(type);
            if (entry is null)
            {
                return false;
            }

            lines.Add(type, new CollectionLineState(entry.Exp, entry.RecvIds));
        }

        snapshot = new CollectionSnapshot(lines);
        return true;
    }

    public static GameState ToGameState(CollectionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var fields = new List<DomainField>();
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var line = snapshot.Line(type);
            if (!double.IsFinite(line.Exp) || line.Exp < 0 || line.Exp > 9_007_199_254_740_991)
            {
                throw new ArgumentOutOfRangeException(nameof(snapshot), "A collection line exp is outside the supported finite range.");
            }

            var recvIds = new ListValue(line.RecvIds.Select(static id => (DomainValue)new IntegerValue(id)).ToArray());
            fields.Add(new DomainField(CollectionGameContracts.LineField(type), new ObjectValue([
                new DomainField("exp", new DecimalValue((decimal)line.Exp)),
                new DomainField("recvIds", recvIds),
            ])));
        }

        return new GameState(CollectionGameContracts.StateSchema, new ObjectValue(fields));
    }

    public static bool TryToSnapshot(GameState? state, out CollectionSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null
            || state.Root is not ObjectValue root
            || !new CollectionGameSchema().TryValidateSnapshot(state, out _))
        {
            return false;
        }

        var lines = new Dictionary<long, CollectionLineState>();
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var value = root.Fields.Single(field => field.Name == CollectionGameContracts.LineField(type)).Value;
            if (value is not ObjectValue line
                || line.Fields.Single(field => field.Name == "exp").Value is not DecimalValue exp
                || line.Fields.Single(field => field.Name == "recvIds").Value is not ListValue recvIds)
            {
                return false;
            }

            lines.Add(type, new CollectionLineState(
                (double)exp.Value,
                recvIds.Items.Select(static item => ((IntegerValue)item).Value).ToArray()));
        }

        snapshot = new CollectionSnapshot(lines);
        return true;
    }

    public static JsonObject ToSyncValue(CollectionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var rwdMap = new JsonObject();
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var line = snapshot.Line(type);
            rwdMap[type.ToString(CultureInfo.InvariantCulture)] = new JsonObject
            {
                ["exp"] = line.Exp,
                ["recvIds"] = new JsonArray(line.RecvIds.Select(static id => (JsonNode)JsonValue.Create(id)!).ToArray()),
            };
        }

        return new JsonObject { ["collectRwdTot"] = new JsonObject { ["rwdMap"] = rwdMap } };
    }
}
