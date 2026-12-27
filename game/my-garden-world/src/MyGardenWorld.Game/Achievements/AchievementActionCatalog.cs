using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Admits exactly one action type with one task id and an increment-by-one expected effect.</summary>
public sealed class AchievementActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == AchievementGameContracts.ClaimAction)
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
            reason = "UnknownAchievementActionType";
            return false;
        }

        return AchievementGameValues.TryReadTaskId(parameters, out _, out reason);
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _))
        {
            reason = "UnknownAchievementActionType";
            return false;
        }

        return AchievementGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _, out reason);
    }
}
