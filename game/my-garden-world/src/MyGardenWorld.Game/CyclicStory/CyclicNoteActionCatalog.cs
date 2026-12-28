using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Catalog for the evaluation-only cyclic-note ledger action. It validates shapes only.</summary>
public sealed class CyclicNoteActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == CyclicNoteEvaluationContracts.EvaluateAction)
        { definition = new ActionTypeDefinition(actionType, VerificationTimeout); return true; }
        definition = null!; return false;
    }

    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownCyclicNoteActionType"; return false; }
        if (!CyclicNoteEvaluationValues.TryReadArguments(parameters)) { reason = "CyclicNoteArgumentsInvalid"; return false; }
        reason = null; return true;
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownCyclicNoteActionType"; return false; }
        if (!CyclicNoteEvaluationValues.TryReadExpectedEffects(expectedEffects, out _, out _))
        { reason = "CyclicNoteExpectedEffectsInvalid"; return false; }
        reason = null; return true;
    }
}
