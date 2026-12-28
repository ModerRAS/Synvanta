using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Whole-snapshot schema for the canonical cyclic-story attempt ledger projection.</summary>
public sealed class CyclicStoryEvaluationGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => CyclicStoryEvaluationContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !CyclicStoryEvaluationStateMapper.TryToLedger(state, out _))
        { validationMessage = "The cyclic-story ledger snapshot is missing, has another schema, or is malformed."; return false; }
        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    { validationMessage = "The cyclic-story ledger projection accepts validated whole snapshots only."; return false; }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    { updatedValue = null!; validationMessage = "The cyclic-story ledger projection accepts whole snapshots only; deltas are not supported."; return false; }
}

public static class CyclicStoryEvaluationStateMapper
{
    public static GameState ToGameState(CyclicStoryAttemptLedger ledger) => new(CyclicStoryEvaluationContracts.StateSchema,
        new ObjectValue([new DomainField("ledgerJson", new TextValue(CyclicStoryAttemptCodec.Serialize(ledger)))]));

    public static bool TryToLedger(GameState? state, out CyclicStoryAttemptLedger? ledger)
    {
        ledger = null;
        if (state is null || state.Schema != CyclicStoryEvaluationContracts.StateSchema
            || state.Root.Fields.Count != 1
            || state.Root.Fields[0].Name != "ledgerJson"
            || state.Root.Fields[0].Value is not TextValue { Value.Length: > 0 } field
            || !CyclicStoryAttemptCodec.TryDeserialize(field.Value, out ledger, out _)
            || CyclicStoryAttemptCodec.Serialize(ledger) != field.Value) return false;
        return true;
    }
}