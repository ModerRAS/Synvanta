using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Admits only single-task recv arguments; no box/enter action exists in this catalog.</summary>
public sealed class DailyTaskActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == DailyTaskGameContracts.ClaimAction)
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
            reason = "UnknownDailyTaskActionType";
            return false;
        }

        return DailyTaskGameValues.TryReadTaskId(parameters, out _, out reason);
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _))
        {
            reason = "UnknownDailyTaskActionType";
            return false;
        }

        return DailyTaskGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _, out reason);
    }
}
