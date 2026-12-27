using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Only the daily-free action exists. No hire, place collection, refresh, or video action is admitted.</summary>
public sealed class PearlDailyFreeActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);
    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == PearlDailyFreeGameContracts.ClaimAction)
        {
            definition = new ActionTypeDefinition(actionType, VerificationTimeout);
            return true;
        }
        definition = null!;
        return false;
    }
    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownPearlDailyFreeActionType"; return false; }
        if (!PearlDailyFreeGameValues.TryReadArguments(parameters)) { reason = "PearlDailyFreeArgumentsInvalid"; return false; }
        reason = null;
        return true;
    }
    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownPearlDailyFreeActionType"; return false; }
        if (!PearlDailyFreeGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _))
        { reason = "PearlDailyFreeExpectedEffectsInvalid"; return false; }
        reason = null;
        return true;
    }
}
