using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Canonical compact JSON of one complete raw sync object. Projection only: field validity is checked by the guard rules, never here.</summary>
public sealed record FlowerUpgradeGuardSyncProjection(string CanonicalSyncJson);

public static class FlowerUpgradeGuardStateMapper
{
    public static bool TryCanonicalize(JsonNode? root, out string? canonicalJson)
    {
        canonicalJson = null;
        if (root is not JsonObject) return false;
        try
        {
            var text = root.ToJsonString();
            using var check = JsonDocument.Parse(text);
            if (check.RootElement.ValueKind != JsonValueKind.Object) return false;
            canonicalJson = text;
            return true;
        }
        catch (JsonException) { return false; }
        catch (ArgumentException) { return false; }
    }

    public static GameState ToGameState(FlowerUpgradeGuardSyncProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        if (!TryReadCanonical(projection.CanonicalSyncJson, out _))
            throw new ArgumentException("The sync projection is not a canonical JSON object.", nameof(projection));
        return new GameState(FlowerUpgradeGuardGameContracts.StateSchema,
            new ObjectValue([new DomainField("sync", new TextValue(projection.CanonicalSyncJson))]));
    }

    public static bool TryToProjection(GameState? state, out FlowerUpgradeGuardSyncProjection? projection)
    {
        projection = null;
        if (state is null || state.Schema != FlowerUpgradeGuardGameContracts.StateSchema) return false;
        if (state.Root is not ObjectValue root || root.Fields.Count != 1) return false;
        var field = root.Fields[0];
        if (field.Name != "sync" || field.Value is not TextValue text) return false;
        if (!TryReadCanonical(text.Value, out var rootNode)) return false;
        projection = new(rootNode!.ToJsonString());
        return true;
    }

    public static bool TryFromSync(JsonNode? sync, out FlowerUpgradeGuardSyncProjection? projection)
    {
        projection = null;
        if (!TryCanonicalize(sync, out var json)) return false;
        projection = new(json!);
        return true;
    }

    public static JsonObject? ToSyncObject(FlowerUpgradeGuardSyncProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        return TryReadCanonical(projection.CanonicalSyncJson, out var root) ? root : null;
    }

    private static bool TryReadCanonical(string? text, out JsonObject? root)
    {
        root = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object || HasDuplicateNames(document.RootElement)) return false;
            var parsed = JsonNode.Parse(text);
            if (parsed is not JsonObject obj) return false;
            if (!string.Equals(obj.ToJsonString(), text, StringComparison.Ordinal)) return false;
            root = obj;
            return true;
        }
        catch (JsonException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static bool HasDuplicateNames(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateNames(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (HasDuplicateNames(item)) return true;
        }
        return false;
    }
}

public sealed class FlowerUpgradeGuardGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => FlowerUpgradeGuardGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !FlowerUpgradeGuardStateMapper.TryToProjection(state, out var projection)
            || projection is null || !FlowerUpgradeGuardStateMapper.TryToProjection(FlowerUpgradeGuardStateMapper.ToGameState(projection), out _))
        {
            validationMessage = "The flower-upgrade guard sync projection is missing, has another schema, or is not canonical.";
            return false;
        }
        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        validationMessage = "The flower-upgrade guard projection accepts whole canonical snapshots only.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "The flower-upgrade guard projection is read-only; deltas are not supported.";
        return false;
    }
}
