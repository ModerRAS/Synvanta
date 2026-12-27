using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using MyGardenWorld.Rules.Collection;

namespace MyGardenWorld.Game.Collection;

/// <summary>Strict engine-domain shapes. Wire arguments are one supported type; candidate ids are durable evidence only.</summary>
public static class CollectionGameValues
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static DomainObject CreateArguments(long type)
    {
        RequireType(type);
        return new DomainObject(
            CollectionGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("type", new IntegerValue(type))]));
    }

    public static bool TryReadType(DomainObject? arguments, out long type, out string? reason)
    {
        type = 0;
        if (arguments is null
            || arguments.Contract != CollectionGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue value
            || value.Fields.Count != 1
            || value.Fields[0].Name != "type"
            || value.Fields[0].Value is not IntegerValue integer)
        {
            reason = "CollectionTypeArgumentInvalid";
            return false;
        }

        return TrySupported(integer.Value, out type, out reason);
    }

    public static ExpectedEffects CreateExpectedEffects(long type, IReadOnlyList<long> candidateTierIds)
    {
        RequireType(type);
        ArgumentNullException.ThrowIfNull(candidateTierIds);
        if (!IsValidIds(candidateTierIds))
        {
            throw new ArgumentException("Candidate tier ids must be non-empty, positive, safe and unique.", nameof(candidateTierIds));
        }

        var evidence = new ListValue(candidateTierIds.Select(static id => (DomainValue)new IntegerValue(id)).ToArray());
        var arguments = new DomainObject(
            CollectionGameContracts.EffectContract,
            new ObjectValue([
                new DomainField("type", new IntegerValue(type)),
                new DomainField("candidateTierIds", evidence),
            ]));
        return new ExpectedEffects(CollectionGameContracts.EffectContract,
            [new ExpectedEffect(CollectionGameContracts.ClaimEffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(
        ExpectedEffects? effects,
        out long type,
        out IReadOnlyList<long> candidateTierIds,
        out string? reason)
    {
        type = 0;
        candidateTierIds = Array.Empty<long>();
        reason = null;
        if (effects is null
            || effects.Contract != CollectionGameContracts.EffectContract
            || effects.Effects.Count != 1
            || effects.Effects[0].Kind != CollectionGameContracts.ClaimEffectKind
            || effects.Effects[0].Arguments.Contract != CollectionGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue value
            || value.Fields.Count != 2)
        {
            reason = "CollectionExpectedEffectsInvalid";
            return false;
        }

        var typeFields = value.Fields.Where(field => field.Name == "type").ToArray();
        var candidateFields = value.Fields.Where(field => field.Name == "candidateTierIds").ToArray();
        if (typeFields.Length != 1
            || typeFields[0].Value is not IntegerValue integer
            || !TrySupported(integer.Value, out type, out _)
            || candidateFields.Length != 1
            || candidateFields[0].Value is not ListValue list)
        {
            reason = "CollectionExpectedEffectsInvalid";
            return false;
        }

        var ids = new List<long>();
        foreach (var item in list.Items)
        {
            if (item is not IntegerValue id || id.Value <= 0 || id.Value > MaxSafeInteger || ids.Contains(id.Value))
            {
                reason = "CollectionExpectedEffectsInvalid";
                return false;
            }

            ids.Add(id.Value);
        }

        if (ids.Count == 0)
        {
            reason = "CollectionExpectedEffectsInvalid";
            return false;
        }

        candidateTierIds = ids;
        return true;
    }

    public static bool TrySupported(long value, out long type, out string? reason)
    {
        type = value;
        if (!CollectionStaticConfig.SupportedTypes.Contains(value))
        {
            reason = "CollectionTypeUnsupported";
            return false;
        }

        reason = null;
        return true;
    }

    private static bool IsValidIds(IReadOnlyList<long> ids)
    {
        var seen = new HashSet<long>();
        return ids.Count > 0 && ids.All(id => id is > 0 and <= MaxSafeInteger && seen.Add(id));
    }

    private static void RequireType(long type)
    {
        if (type is not (11 or 12 or 13))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }
    }
}
