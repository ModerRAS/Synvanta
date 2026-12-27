using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.BenefitBox;

public sealed class BenefitBoxActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);
    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == BenefitBoxGameContracts.DrawAction) { definition = new ActionTypeDefinition(actionType, VerificationTimeout); return true; }
        definition = null!; return false;
    }
    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownBenefitBoxActionType"; return false; }
        if (!BenefitBoxGameValues.TryReadArguments(parameters)) { reason = "BenefitBoxArgumentsInvalid"; return false; }
        reason = null; return true;
    }
    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownBenefitBoxActionType"; return false; }
        if (!BenefitBoxGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _))
        { reason = "BenefitBoxExpectedEffectsInvalid"; return false; }
        reason = null; return true;
    }
}
