using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Whole-snapshot schema for the canonical cyclic-note attempt ledger projection.</summary>
public sealed class CyclicNoteEvaluationGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => CyclicNoteEvaluationContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !CyclicNoteEvaluationStateMapper.TryToLedger(state, out _))
        { validationMessage = "The cyclic-note ledger snapshot is missing, has another schema, or is malformed."; return false; }
        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    { validationMessage = "The cyclic-note ledger projection accepts validated whole snapshots only."; return false; }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    { updatedValue = null!; validationMessage = "The cyclic-note ledger projection accepts whole snapshots only; deltas are not supported."; return false; }
}

public static class CyclicNoteEvaluationStateMapper
{
    public static GameState ToGameState(CyclicNoteAttemptLedger ledger) => new(CyclicNoteEvaluationContracts.StateSchema,
        new ObjectValue([new DomainField("ledgerJson", new TextValue(CyclicNoteAttemptCodec.Serialize(ledger)))]));

    public static bool TryToLedger(GameState? state, out CyclicNoteAttemptLedger? ledger)
    {
        ledger = null;
        if (state is null || state.Schema != CyclicNoteEvaluationContracts.StateSchema
            || state.Root.Fields.Count != 1
            || state.Root.Fields[0].Name != "ledgerJson"
            || state.Root.Fields[0].Value is not TextValue { Value.Length: > 0 } field
            || !CyclicNoteAttemptCodec.TryDeserialize(field.Value, out ledger, out _)
            || CyclicNoteAttemptCodec.Serialize(ledger) != field.Value) return false;
        return true;
    }
}
