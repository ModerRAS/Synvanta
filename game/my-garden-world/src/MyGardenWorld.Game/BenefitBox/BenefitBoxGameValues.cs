using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.BenefitBox;

public static class BenefitBoxGameValues
{
    public static DomainObject CreateArguments() => new(BenefitBoxGameContracts.ArgumentContract, new ObjectValue([]));
    public static bool TryReadArguments(DomainObject? arguments) => arguments is not null
        && arguments.Contract == BenefitBoxGameContracts.ArgumentContract && arguments.Values is ObjectValue { Fields.Count: 0 };

    public static ExpectedEffects CreateExpectedEffects(long previousDrawCnt, long previousResetAtUnixMs)
    {
        if (previousDrawCnt < 0 || previousResetAtUnixMs <= 0) throw new ArgumentOutOfRangeException(nameof(previousDrawCnt));
        var arguments = new DomainObject(BenefitBoxGameContracts.EffectContract, new ObjectValue([
            new DomainField("previousDrawCnt", new IntegerValue(previousDrawCnt)),
            new DomainField("previousResetAtUnixMs", new IntegerValue(previousResetAtUnixMs)),
        ]));
        return new ExpectedEffects(BenefitBoxGameContracts.EffectContract,
            [new ExpectedEffect(BenefitBoxGameContracts.EffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out long previousDrawCnt, out long previousResetAtUnixMs, out string? reason)
    {
        previousDrawCnt = previousResetAtUnixMs = 0; reason = "BenefitBoxExpectedEffectsInvalid";
        if (effects is null || effects.Contract != BenefitBoxGameContracts.EffectContract || effects.Effects.Count != 1
            || effects.Effects[0].Kind != BenefitBoxGameContracts.EffectKind
            || effects.Effects[0].Arguments.Contract != BenefitBoxGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue { Fields.Count: 2 } values) return false;
        var draws = values.Fields.Where(static f => f.Name == "previousDrawCnt").ToArray();
        var resets = values.Fields.Where(static f => f.Name == "previousResetAtUnixMs").ToArray();
        if (draws.Length != 1 || draws[0].Value is not IntegerValue { Value: >= 0 } draw
            || resets.Length != 1 || resets[0].Value is not IntegerValue { Value: > 0 } reset) return false;
        previousDrawCnt = draw.Value; previousResetAtUnixMs = reset.Value; reason = null; return true;
    }
}
