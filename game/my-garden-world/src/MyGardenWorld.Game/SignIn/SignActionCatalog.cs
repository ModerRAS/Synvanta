using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Declares the two sign-in actions and enforces their argument and expected-effect shapes.</summary>
public sealed class SignActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == SignGameContracts.DailySignAction || actionType == SignGameContracts.GradeRewardAction)
        {
            definition = new ActionTypeDefinition(actionType, VerificationTimeout);
            return true;
        }

        definition = null!;
        return false;
    }

    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _))
        {
            reason = "UnknownSignActionType";
            return false;
        }

        return SignGameValues.TryReadCommand(actionType, parameters, out _, out reason);
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        reason = null;
        if (expectedEffects is null
            || expectedEffects.Contract != SignGameContracts.EffectContract
            || expectedEffects.Effects.Count != 1)
        {
            reason = "SignExpectedEffectsShapeInvalid";
            return false;
        }

        var expectedKind = actionType == SignGameContracts.DailySignAction
            ? SignGameContracts.DailyEffectKind
            : actionType == SignGameContracts.GradeRewardAction
                ? SignGameContracts.GradeEffectKind
                : null;
        if (expectedKind is null)
        {
            reason = "UnknownSignActionType";
            return false;
        }

        var effect = expectedEffects.Effects[0];
        if (!string.Equals(effect.Kind, expectedKind, StringComparison.Ordinal))
        {
            reason = "SignExpectedEffectKindMismatch";
            return false;
        }

        return SignGameValues.TryReadCommand(actionType, effect.Arguments, out _, out reason);
    }
}
