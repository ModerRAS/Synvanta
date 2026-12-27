using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.FreeWater;

public sealed class FreeWaterActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);
    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == FreeWaterGameContracts.RecvAction) { definition = new ActionTypeDefinition(actionType, VerificationTimeout); return true; }
        definition = null!; return false;
    }
    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownFreeWaterActionType"; return false; }
        if (!FreeWaterGameValues.TryReadArguments(parameters, out _, out _)) { reason = "FreeWaterArgumentsInvalid"; return false; }
        reason = null; return true;
    }
    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownFreeWaterActionType"; return false; }
        if (!FreeWaterGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _)) { reason = "FreeWaterExpectedEffectsInvalid"; return false; }
        reason = null; return true;
    }
}