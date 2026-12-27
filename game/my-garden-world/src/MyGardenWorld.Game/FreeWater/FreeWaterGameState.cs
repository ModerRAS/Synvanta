using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;
using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FreeWater;

public sealed class FreeWaterGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => FreeWaterGameContracts.StateSchema;
    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !FreeWaterGameStateMapper.TryToSnapshot(state, out _))
        { validationMessage = "The free-water snapshot is missing, has another schema, or is malformed."; return false; }
        validationMessage = null; return true;
    }
    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    { validationMessage = "The free-water projection accepts validated whole snapshots only."; return false; }
    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    { updatedValue = null!; validationMessage = "The free-water projection accepts whole snapshots only; deltas are not supported."; return false; }
}

public sealed record FreeWaterGameSnapshot(long AuthoritativeWater, long RTimeUnixMs, IReadOnlyList<int> ReceivedIndices);

public static class FreeWaterGameStateMapper
{
    public static GameState ToGameState(FreeWaterGameSnapshot snapshot) => new(FreeWaterGameContracts.StateSchema,
        new ObjectValue([
            new DomainField("water", new IntegerValue(snapshot.AuthoritativeWater)),
            new DomainField("rTime", new IntegerValue(snapshot.RTimeUnixMs)),
            new DomainField("recvIdx", new ListValue(snapshot.ReceivedIndices.Select(static i => (DomainValue)new IntegerValue(i)).ToArray())),
        ]));

    public static bool TryToSnapshot(GameState? state, out FreeWaterGameSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null || state.Schema != FreeWaterGameContracts.StateSchema || state.Root.Fields.Count != 3) return false;
        var water = state.Root.Fields[0]; var rTime = state.Root.Fields[1]; var indices = state.Root.Fields[2];
        if (water.Name != "water" || water.Value is not IntegerValue { Value: >= 0 } waterValue
            || rTime.Name != "rTime" || rTime.Value is not IntegerValue { Value: > 0 } rTimeValue
            || indices.Name != "recvIdx" || indices.Value is not ListValue list) return false;
        var received = new List<int>();
        foreach (var item in list.Items)
        {
            if (item is not IntegerValue { Value: >= 0 and <= int.MaxValue } index) return false;
            received.Add((int)index.Value);
        }
        snapshot = new(waterValue.Value, rTimeValue.Value, received.AsReadOnly());
        return true;
    }

    public static bool TryFromSync(JsonNode? syncValue, out FreeWaterGameSnapshot snapshot)
    {
        snapshot = null!;
        var authority = WaterDropAuthorityReader.Read(syncValue);
        if (!authority.Known || authority.Count is not >= 0) return false;
        if (!FreeWaterEligibilityPlanner.TryLedger(syncValue, out var ledger, out _) || ledger is null) return false;
        if (!ledger.TryGetPropertyValue("rTime", out var rTimeNode) || rTimeNode is null
            || !PearlDailyFreePlanner.TryParseExplicitDate(rTimeNode, out var rTimeMs)
            || !ledger.TryGetPropertyValue("recvIdx", out var idxNode) || idxNode is not JsonArray array) return false;
        var list = new List<int>();
        foreach (var item in array)
        {
            if (!TryNonNegativeInt(item, out var idx)) return false;
            list.Add(idx);
        }
        snapshot = new(authority.Count.Value, rTimeMs, list.AsReadOnly());
        return true;
    }

    public static JsonObject ToSyncValue(FreeWaterGameSnapshot snapshot) => new()
    {
        ["freeWater"] = new JsonObject
        {
            ["rTime"] = snapshot.RTimeUnixMs,
            ["recvIdx"] = new JsonArray(snapshot.ReceivedIndices.Select(static i => JsonValue.Create(i)).ToArray()),
        },
    };

    private static bool TryNonNegativeInt(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || real < 0 || real > int.MaxValue || Math.Truncate(real) != real) return false;
            value = (int)real; return true;
        }
        if (json.TryGetValue<long>(out var l) && l >= 0 && l <= int.MaxValue) { value = (int)l; return true; }
        if (json.TryGetValue<int>(out var i) && i >= 0) { value = i; return true; }
        return false;
    }
}
