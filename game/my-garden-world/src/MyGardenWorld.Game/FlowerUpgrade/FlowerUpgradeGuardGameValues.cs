using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Exact argument/effect shapes. Expected level evidence is not a request payload or a promise of success.</summary>
public static class FlowerUpgradeGuardGameValues
{
    public static DomainObject CreateArguments(long flowerId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(flowerId);
        return new(FlowerUpgradeGuardGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("flowerId", new IntegerValue(flowerId))]));
    }

    public static bool TryReadArguments(DomainObject? arguments, out long flowerId)
    {
        flowerId = 0;
        if (arguments is null || arguments.Contract != FlowerUpgradeGuardGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue { Fields.Count: 1 } values
            || values.Fields[0].Name != "flowerId"
            || values.Fields[0].Value is not IntegerValue { Value: > 0 } id) return false;
        flowerId = id.Value;
        return true;
    }

    public static ExpectedEffects CreateExpectedEffects(long flowerId, long beforeLevel, long goldCost, long eliteItemId, long eliteCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(flowerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(beforeLevel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(goldCost);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eliteItemId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eliteCost);
        var payload = new DomainObject(FlowerUpgradeGuardGameContracts.EffectContract, new ObjectValue([
            new DomainField("flowerId", new IntegerValue(flowerId)), new DomainField("beforeLevel", new IntegerValue(beforeLevel)),
            new DomainField("goldCost", new IntegerValue(goldCost)), new DomainField("eliteItemId", new IntegerValue(eliteItemId)),
            new DomainField("eliteCost", new IntegerValue(eliteCost))]));
        return new ExpectedEffects(FlowerUpgradeGuardGameContracts.EffectContract,
            [new ExpectedEffect(FlowerUpgradeGuardGameContracts.EffectKind, payload)]);
    }

    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out long flowerId, out long beforeLevel,
        out long goldCost, out long eliteItemId, out long eliteCost)
    {
        flowerId = 0; beforeLevel = 0; goldCost = 0; eliteItemId = 0; eliteCost = 0;
        if (effects is null || effects.Contract != FlowerUpgradeGuardGameContracts.EffectContract || effects.Effects.Count != 1
            || effects.Effects[0].Kind != FlowerUpgradeGuardGameContracts.EffectKind
            || effects.Effects[0].Arguments is not { Contract: var contract, Values: ObjectValue { Fields.Count: 5 } fields }
            || contract != FlowerUpgradeGuardGameContracts.EffectContract) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields.Fields)
            if (!names.Add(field.Name) || field.Name is not ("flowerId" or "beforeLevel" or "goldCost" or "eliteItemId" or "eliteCost")
                || field.Value is not IntegerValue { Value: > 0 }) return false;
        long Value(string name) => ((IntegerValue)fields.Fields.First(f => f.Name == name).Value).Value;
        flowerId = Value("flowerId"); beforeLevel = Value("beforeLevel"); goldCost = Value("goldCost"); eliteItemId = Value("eliteItemId"); eliteCost = Value("eliteCost");
        return true;
    }
}

public sealed class FlowerUpgradeGuardActionCatalog : IActionCatalog
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(60);

    public bool TryGet(ActionType actionType, out ActionTypeDefinition definition)
    {
        if (actionType == FlowerUpgradeGuardGameContracts.UpgradeAction)
        {
            definition = new ActionTypeDefinition(actionType, VerificationTimeout);
            return true;
        }
        definition = null!;
        return false;
    }

    public bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownFlowerUpgradeActionType"; return false; }
        if (!FlowerUpgradeGuardGameValues.TryReadArguments(parameters, out _)) { reason = "FlowerUpgradeInvalidArguments"; return false; }
        reason = null;
        return true;
    }

    public bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason)
    {
        if (!TryGet(actionType, out _)) { reason = "UnknownFlowerUpgradeActionType"; return false; }
        if (!FlowerUpgradeGuardGameValues.TryReadExpectedEffects(expectedEffects, out _, out _, out _, out _, out _)) { reason = "FlowerUpgradeInvalidExpectedEffects"; return false; }
        reason = null;
        return true;
    }
}