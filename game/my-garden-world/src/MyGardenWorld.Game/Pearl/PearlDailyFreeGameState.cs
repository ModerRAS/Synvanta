using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Minimal pearl daily-free ledger projection: only the explicit recvDailyDate is normalized.</summary>
public sealed class PearlDailyFreeGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => PearlDailyFreeGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !PearlDailyFreeGameStateMapper.TryToSnapshot(state, out _))
        {
            validationMessage = "Pearl daily-free snapshot is missing, has another schema, or is malformed.";
            return false;
        }
        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        validationMessage = "Pearl daily-free accepts validated snapshots only.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "Pearl daily-free accepts whole snapshots only; deltas are not supported.";
        return false;
    }
}

public sealed record PearlDailyFreeGameSnapshot(long RecvDailyDateUnixMs);

public static class PearlDailyFreeGameStateMapper
{
    public static GameState ToGameState(long recvDailyDateUnixMs)
    {
        if (!IsValid(recvDailyDateUnixMs)) throw new ArgumentOutOfRangeException(nameof(recvDailyDateUnixMs));
        return new GameState(PearlDailyFreeGameContracts.StateSchema,
            new ObjectValue([new DomainField("recvDailyDate", new IntegerValue(recvDailyDateUnixMs))]));
    }

    public static bool TryToSnapshot(GameState? state, out PearlDailyFreeGameSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null || state.Schema != PearlDailyFreeGameContracts.StateSchema
            || state.Root.Fields.Count != 1 || state.Root.Fields[0].Name != "recvDailyDate"
            || state.Root.Fields[0].Value is not IntegerValue integer || !IsValid(integer.Value))
        {
            return false;
        }
        snapshot = new PearlDailyFreeGameSnapshot(integer.Value);
        return true;
    }

    public static bool TryFromSync(JsonNode? syncValue, out PearlDailyFreeGameSnapshot snapshot)
    {
        snapshot = null!;
        if (syncValue is not JsonObject root || root["pearlTot"] is not JsonObject total
            || total["pearl"] is not JsonObject ledger || !ledger.TryGetPropertyValue("recvDailyDate", out var node)
            || !PearlDailyFreePlanner.TryParseExplicitDate(node, out var dateMs)
            || !IsValid(dateMs))
        {
            return false;
        }
        snapshot = new PearlDailyFreeGameSnapshot(dateMs);
        return true;
    }

    public static JsonObject ToSyncValue(PearlDailyFreeGameSnapshot snapshot) =>
        ToSyncValue(snapshot.RecvDailyDateUnixMs);

    public static JsonObject ToSyncValue(long recvDailyDateUnixMs) => new()
    {
        ["pearlTot"] = new JsonObject
        {
            ["pearl"] = new JsonObject { ["recvDailyDate"] = recvDailyDateUnixMs },
        },
    };

    private static bool IsValid(long value) => value > 0;
}
