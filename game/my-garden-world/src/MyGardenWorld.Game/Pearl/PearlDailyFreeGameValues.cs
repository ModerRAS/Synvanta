using System.Globalization;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.Pearl;

public static class PearlDailyFreeGameValues
{
    public static DomainObject CreateArguments() =>
        new(PearlDailyFreeGameContracts.ArgumentContract, new ObjectValue([]));

    public static bool TryReadArguments(DomainObject? arguments) =>
        arguments is not null && arguments.Contract == PearlDailyFreeGameContracts.ArgumentContract
        && arguments.Values is ObjectValue { Fields.Count: 0 };

    public static ExpectedEffects CreateExpectedEffects(long previousRecvDailyDateUnixMs, string expectedLocalDay)
    {
        if (previousRecvDailyDateUnixMs <= 0
            || !DateOnly.TryParseExact(expectedLocalDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
        {
            throw new ArgumentException("Pearl daily-free expected effects require a positive baseline date and canonical local day.");
        }
        var arguments = new DomainObject(PearlDailyFreeGameContracts.EffectContract,
            new ObjectValue([
                new DomainField("previousRecvDailyDateUnixMs", new IntegerValue(previousRecvDailyDateUnixMs)),
                new DomainField("expectedLocalDay", new TextValue(expectedLocalDay)),
            ]));
        return new ExpectedEffects(PearlDailyFreeGameContracts.EffectContract,
            [new ExpectedEffect(PearlDailyFreeGameContracts.EffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out long previousRecvDailyDateUnixMs,
        out string expectedLocalDay, out string? reason)
    {
        previousRecvDailyDateUnixMs = 0;
        expectedLocalDay = string.Empty;
        if (effects is null || effects.Contract != PearlDailyFreeGameContracts.EffectContract
            || effects.Effects.Count != 1 || effects.Effects[0].Kind != PearlDailyFreeGameContracts.EffectKind
            || effects.Effects[0].Arguments.Contract != PearlDailyFreeGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue { Fields.Count: 2 } values)
        {
            reason = "PearlDailyFreeExpectedEffectsInvalid";
            return false;
        }
        var previous = values.Fields.Where(static field => field.Name == "previousRecvDailyDateUnixMs").ToArray();
        var day = values.Fields.Where(static field => field.Name == "expectedLocalDay").ToArray();
        if (previous.Length != 1 || previous[0].Value is not IntegerValue { Value: > 0 } previousValue
            || day.Length != 1 || day[0].Value is not TextValue { Value: var dayValue }
            || !DateOnly.TryParseExact(dayValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            reason = "PearlDailyFreeExpectedEffectsInvalid";
            return false;
        }
        previousRecvDailyDateUnixMs = previousValue.Value;
        expectedLocalDay = dayValue;
        reason = null;
        return true;
    }
}
