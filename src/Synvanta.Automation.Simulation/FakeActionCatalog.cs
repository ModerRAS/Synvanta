using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace Synvanta.Automation.Simulation;

public static class FakeActionContracts
{
    public const string BuyItemAction = "BuyItem";
    public const string GainExperienceAction = "GainExperience";
    public const string BuyItemParameters = "fake.buy-item";
    public const string GainExperienceParameters = "fake.gain-experience";
    public const string ExpectedEffects = "fake.effects";
    public const string EffectArguments = "fake.effect.args";
    public const string BalanceAtLeastPrecondition = "fake.balance-at-least";
    public const string BalanceAtLeastArguments = "fake.balance-at-least.args";
    public const string BuyItemEffectKind = "buy-item";
    public const string GainExperienceEffectKind = "gain-experience";
    public const int ContractVersion = 1;
    public const long MaxQuantity = 1_000_000;
    public const long BuyItemUnitPrice = 10;

    public static readonly DomainContractRef BuyItemParametersRef = new(BuyItemParameters, ContractVersion);
    public static readonly DomainContractRef GainExperienceParametersRef = new(GainExperienceParameters, ContractVersion);
    public static readonly DomainContractRef ExpectedEffectsRef = new(ExpectedEffects, ContractVersion);
    public static readonly DomainContractRef EffectArgumentsRef = new(EffectArguments, ContractVersion);
    public static readonly DomainContractRef BalanceAtLeastRef = new(BalanceAtLeastPrecondition, ContractVersion);
    public static readonly DomainContractRef BalanceAtLeastArgumentsRef = new(BalanceAtLeastArguments, ContractVersion);
    public static readonly ActionType BuyItemType = new(BuyItemAction);
    public static readonly ActionType GainExperienceType = new(GainExperienceAction);
}

/// <summary>Fictional action catalog. It knows only fake action names and parameter/effect contracts.</summary>
public sealed class FakeActionCatalog : IActionCatalog
{
    private readonly TimeSpan _verificationTimeout;

    public FakeActionCatalog(TimeSpan? verificationTimeout = null)
    {
        _verificationTimeout = verificationTimeout ?? TimeSpan.FromSeconds(5);
        if (_verificationTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(verificationTimeout), "Verification timeout must be positive.");
        }
    }

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType.Value is FakeActionContracts.BuyItemAction or FakeActionContracts.GainExperienceAction)
        {
            definition = new ActionTypeDefinition(actionType, _verificationTimeout, AllowedInNormalMode: true);
            return true;
        }

        definition = null!;
        return false;
    }

    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (parameters is null)
        {
            reason = "Parameters are required.";
            return false;
        }

        if (actionType.Value == FakeActionContracts.BuyItemAction)
        {
            return TryValidateSingleInteger(parameters, FakeActionContracts.BuyItemParametersRef, "quantity", out reason);
        }

        if (actionType.Value == FakeActionContracts.GainExperienceAction)
        {
            return TryValidateSingleInteger(parameters, FakeActionContracts.GainExperienceParametersRef, "amount", out reason);
        }

        reason = $"Unknown fake action type '{actionType.Value}'.";
        return false;
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (expectedEffects is null || expectedEffects.Contract != FakeActionContracts.ExpectedEffectsRef)
        {
            reason = "Expected effects must use the fake.effects v1 contract.";
            return false;
        }

        if (expectedEffects.Effects is null || expectedEffects.Effects.Count != 1)
        {
            reason = "Fake actions declare exactly one expected effect.";
            return false;
        }

        var effect = expectedEffects.Effects[0];
        var (expectedKind, expectedField) = actionType.Value switch
        {
            FakeActionContracts.BuyItemAction => (FakeActionContracts.BuyItemEffectKind, "quantity"),
            FakeActionContracts.GainExperienceAction => (FakeActionContracts.GainExperienceEffectKind, "amount"),
            _ => (string.Empty, string.Empty),
        };
        if (expectedKind.Length == 0 || !string.Equals(effect.Kind, expectedKind, StringComparison.Ordinal))
        {
            reason = "Expected effect kind does not match the action type.";
            return false;
        }

        if (effect.Arguments is null
            || effect.Arguments.Contract != FakeActionContracts.EffectArgumentsRef
            || !TryReadSingleField(effect.Arguments, expectedField, out var argumentValue))
        {
            reason = "Expected effect arguments are malformed.";
            return false;
        }

        reason = null;
        return argumentValue > 0 && argumentValue <= FakeActionContracts.MaxQuantity;
    }

    private static bool TryValidateSingleInteger(
        DomainObject parameters,
        DomainContractRef expectedContract,
        string fieldName,
        out string? reason)
    {
        if (parameters.Contract != expectedContract)
        {
            reason = $"Parameters must use contract '{expectedContract.Id}' v{expectedContract.Version}.";
            return false;
        }

        if (!TryReadSingleField(parameters, fieldName, out var value))
        {
            reason = $"Parameters must contain exactly one integer field '{fieldName}'.";
            return false;
        }

        if (value <= 0 || value > FakeActionContracts.MaxQuantity)
        {
            reason = $"Parameter '{fieldName}' must be between 1 and {FakeActionContracts.MaxQuantity}.";
            return false;
        }

        reason = null;
        return true;
    }

    internal static bool TryReadSingleField(DomainObject value, string fieldName, out long integer)
    {
        integer = 0;
        var fields = value.Values?.Fields;
        if (fields is null || fields.Count != 1 || !string.Equals(fields[0].Name, fieldName, StringComparison.Ordinal))
        {
            return false;
        }

        if (fields[0].Value is not IntegerValue typed)
        {
            return false;
        }

        integer = typed.Value;
        return true;
    }
}
