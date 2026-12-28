using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Catalog for the evaluation-only cyclic-story ledger action. It validates shapes only.</summary>
public sealed class CyclicStoryActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == CyclicStoryEvaluationContracts.EvaluateAction)
        { definition = new ActionTypeDefinition(actionType, VerificationTimeout); return true; }
        definition = null!; return false;
    }

    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownCyclicStoryActionType"; return false; }
        if (!CyclicStoryEvaluationValues.TryReadArguments(parameters)) { reason = "CyclicStoryArgumentsInvalid"; return false; }
        reason = null; return true;
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownCyclicStoryActionType"; return false; }
        if (!CyclicStoryEvaluationValues.TryReadExpectedEffects(expectedEffects, out _, out _))
        { reason = "CyclicStoryExpectedEffectsInvalid"; return false; }
        reason = null; return true;
    }
}