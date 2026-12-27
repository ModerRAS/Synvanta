using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Collection;

/// <summary>Admits exactly one action with {type} and candidate tier ids as expected-effect evidence only.</summary>
public sealed class CollectionActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == CollectionGameContracts.ClaimAction)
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
            reason = "UnknownCollectionActionType";
            return false;
        }

        return CollectionGameValues.TryReadType(parameters, out _, out reason);
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _))
        {
            reason = "UnknownCollectionActionType";
            return false;
        }

        return CollectionGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out reason);
    }
}
