using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.BenefitBox;

public sealed class BenefitBoxGameSchema : IGameStateSchema
{
    public StateSchemaRef Schema => BenefitBoxGameContracts.StateSchema;
    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null || state.Schema != Schema || !BenefitBoxGameStateMapper.TryToSnapshot(state, out _))
        { validationMessage = "The benefit box ledger snapshot is missing, has another schema, or is malformed."; return false; }
        validationMessage = null;
        return true;
    }
    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    { validationMessage = "The benefit box projection accepts validated whole snapshots only."; return false; }
    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    { updatedValue = null!; validationMessage = "The benefit box projection accepts whole snapshots only; deltas are not supported."; return false; }
}

public static class BenefitBoxGameStateMapper
{
    public static GameState ToGameState(BenefitBoxLedgerSnapshot snapshot) => new(BenefitBoxGameContracts.StateSchema,
        new ObjectValue([
            new DomainField("drawCnt", new IntegerValue(snapshot.DrawCnt)),
            new DomainField("resetCntTime", new IntegerValue(snapshot.ResetAtUnixMs)),
        ]));

    public static bool TryToSnapshot(GameState? state, out BenefitBoxLedgerSnapshot snapshot)
    {
        snapshot = null!;
        if (state is null || state.Schema != BenefitBoxGameContracts.StateSchema || state.Root.Fields.Count != 2
            || state.Root.Fields[0].Name != "drawCnt" || state.Root.Fields[0].Value is not IntegerValue { Value: >= 0 } draw
            || state.Root.Fields[1].Name != "resetCntTime" || state.Root.Fields[1].Value is not IntegerValue { Value: > 0 } reset)
            return false;
        snapshot = new BenefitBoxLedgerSnapshot(draw.Value, reset.Value);
        return true;
    }

    public static bool TryFromSync(System.Text.Json.Nodes.JsonNode? syncValue, out BenefitBoxLedgerSnapshot snapshot) =>
        BenefitBoxStatusReader.TryReadLedger(syncValue, out snapshot, out _);
}
