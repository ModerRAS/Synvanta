using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Task claims carry {id}; type/target are durable expected-effect evidence, not wire fields.</summary>
public static class DailyTaskGameValues
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static DomainObject CreateArguments(long taskId)
    {
        RequireTaskId(taskId);
        return new DomainObject(
            DailyTaskGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("taskId", new IntegerValue(taskId))]));
    }

    public static bool TryReadTaskId(DomainObject? arguments, out long taskId, out string? reason)
    {
        taskId = 0;
        if (arguments is null
            || arguments.Contract != DailyTaskGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue value
            || value.Fields.Count != 1
            || value.Fields[0].Name != "taskId"
            || value.Fields[0].Value is not IntegerValue integer
            || integer.Value <= 0 || integer.Value > MaxSafeInteger)
        {
            reason = "DailyTaskIdArgumentInvalid";
            return false;
        }

        taskId = integer.Value;
        reason = null;
        return true;
    }

    public static ExpectedEffects CreateExpectedEffects(long taskId, long type, double targetCount)
    {
        RequireTaskId(taskId);
        if (type <= 0 || type > MaxSafeInteger || !double.IsFinite(targetCount) || targetCount <= 0 || targetCount > MaxSafeInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(targetCount), "Daily task type and target must be positive finite safe values.");
        }

        var arguments = new DomainObject(
            DailyTaskGameContracts.EffectContract,
            new ObjectValue([
                new DomainField("taskId", new IntegerValue(taskId)),
                new DomainField("type", new IntegerValue(type)),
                new DomainField("targetCount", new DecimalValue((decimal)targetCount)),
            ]));
        return new ExpectedEffects(DailyTaskGameContracts.EffectContract,
            [new ExpectedEffect(DailyTaskGameContracts.ClaimEffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(
        ExpectedEffects? effects,
        out long taskId,
        out long type,
        out double targetCount,
        out string? reason)
    {
        taskId = type = 0;
        targetCount = 0;
        if (effects is null
            || effects.Contract != DailyTaskGameContracts.EffectContract
            || effects.Effects.Count != 1
            || effects.Effects[0].Kind != DailyTaskGameContracts.ClaimEffectKind
            || effects.Effects[0].Arguments.Contract != DailyTaskGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue value
            || value.Fields.Count != 3)
        {
            reason = "DailyTaskExpectedEffectsInvalid";
            return false;
        }

        var idFields = value.Fields.Where(field => field.Name == "taskId").ToArray();
        var typeFields = value.Fields.Where(field => field.Name == "type").ToArray();
        var targetFields = value.Fields.Where(field => field.Name == "targetCount").ToArray();
        if (idFields.Length != 1 || idFields[0].Value is not IntegerValue { Value: > 0 and <= MaxSafeInteger } id
            || typeFields.Length != 1 || typeFields[0].Value is not IntegerValue { Value: > 0 and <= MaxSafeInteger } kind
            || targetFields.Length != 1 || targetFields[0].Value is not DecimalValue { Value: > 0 } target
            || target.Value > MaxSafeInteger)
        {
            reason = "DailyTaskExpectedEffectsInvalid";
            return false;
        }

        taskId = id.Value;
        type = kind.Value;
        targetCount = (double)target.Value;
        reason = null;
        return true;
    }

    private static void RequireTaskId(long taskId)
    {
        if (taskId <= 0 || taskId > MaxSafeInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(taskId));
        }
    }
}
