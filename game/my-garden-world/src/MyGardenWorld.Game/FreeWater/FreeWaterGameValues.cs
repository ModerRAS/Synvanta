using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.FreeWater;

public static class FreeWaterGameValues
{
    public static DomainObject CreateArguments(int idx)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(idx);
        return new(FreeWaterGameContracts.ArgumentContract, new ObjectValue([new DomainField("idx", new IntegerValue(idx))]));
    }
    public static bool TryReadArguments(DomainObject? arguments, out int idx, out string? reason)
    {
        idx = 0; reason = "FreeWaterArgumentsInvalid";
        if (arguments is null || arguments.Contract != FreeWaterGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue { Fields.Count: 1 } values
            || values.Fields[0].Name != "idx" || values.Fields[0].Value is not IntegerValue { Value: >= 0 and <= int.MaxValue } value) return false;
        idx = (int)value.Value; reason = null; return true;
    }
    public static ExpectedEffects CreateExpectedEffects(long beforeWater, int idx)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(beforeWater);
        ArgumentOutOfRangeException.ThrowIfNegative(idx);
        var args = new DomainObject(FreeWaterGameContracts.EffectContract, new ObjectValue([
            new DomainField("beforeWater", new IntegerValue(beforeWater)), new DomainField("idx", new IntegerValue(idx))]));
        return new ExpectedEffects(FreeWaterGameContracts.EffectContract,
            [new ExpectedEffect(FreeWaterGameContracts.EffectKind, args)]);
    }
    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out long beforeWater, out int idx, out string? reason)
    {
        beforeWater = 0; idx = 0; reason = "FreeWaterExpectedEffectsInvalid";
        if (effects is null || effects.Contract != FreeWaterGameContracts.EffectContract || effects.Effects.Count != 1
            || effects.Effects[0].Kind != FreeWaterGameContracts.EffectKind
            || effects.Effects[0].Arguments.Contract != FreeWaterGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue { Fields.Count: 2 } values) return false;
        var water = values.Fields.Where(static f => f.Name == "beforeWater").ToArray();
        var slots = values.Fields.Where(static f => f.Name == "idx").ToArray();
        if (water.Length != 1 || water[0].Value is not IntegerValue { Value: >= 0 } w
            || slots.Length != 1 || slots[0].Value is not IntegerValue { Value: >= 0 and <= int.MaxValue } i) return false;
        beforeWater = w.Value; idx = (int)i.Value; reason = null; return true;
    }
}
