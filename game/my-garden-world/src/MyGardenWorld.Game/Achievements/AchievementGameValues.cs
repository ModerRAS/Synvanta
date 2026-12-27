using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Builds and reads strict engine-domain shapes. The only wire argument is the selected task id.</summary>
public static class AchievementGameValues
{
    public static DomainObject CreateArguments(long taskId)
    {
        RequireTaskId(taskId);
        return new DomainObject(
            AchievementGameContracts.ArgumentContract,
            new ObjectValue([new DomainField(AchievementStateFields.TaskId, new IntegerValue(taskId))]));
    }

    public static bool TryReadTaskId(DomainObject? arguments, out long taskId, out string? reason)
    {
        taskId = 0;
        if (arguments is null
            || arguments.Contract != AchievementGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue value
            || value.Fields.Count != 1
            || value.Fields[0].Name != AchievementStateFields.TaskId
            || value.Fields[0].Value is not IntegerValue integer
            || integer.Value <= 0
            || integer.Value > AchievementGameContracts.MaxSafeInteger)
        {
            reason = "AchievementTaskIdInvalid";
            return false;
        }

        taskId = integer.Value;
        reason = null;
        return true;
    }

    public static ExpectedEffects CreateExpectedEffects(long taskId, long beforeRecvCount = 0)
    {
        RequireTaskId(taskId);
        if (beforeRecvCount is < 0 or > AchievementGameContracts.MaxSafeInteger - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(beforeRecvCount));
        }

        var arguments = new DomainObject(
            AchievementGameContracts.EffectContract,
            new ObjectValue([
                new DomainField(AchievementStateFields.TaskId, new IntegerValue(taskId)),
                new DomainField(AchievementStateFields.Group, new IntegerValue(taskId / 10_000)),
                new DomainField(AchievementStateFields.BeforeRecvCount, new IntegerValue(beforeRecvCount)),
            ]));
        return new ExpectedEffects(AchievementGameContracts.EffectContract, [new ExpectedEffect(AchievementGameContracts.ClaimEffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out long taskId, out long group, out long beforeRecvCount, out string? reason)
    {
        taskId = group = beforeRecvCount = 0;
        reason = null;
        if (effects is null
            || effects.Contract != AchievementGameContracts.EffectContract
            || effects.Effects.Count != 1
            || effects.Effects[0].Kind != AchievementGameContracts.ClaimEffectKind
            || effects.Effects[0].Arguments.Contract != AchievementGameContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue value)
        {
            reason = "AchievementExpectedEffectsInvalid";
            return false;
        }

        var fields = value.Fields;
        if (fields.Count != 3
            || !TryField(fields, AchievementStateFields.TaskId, out taskId)
            || !TryField(fields, AchievementStateFields.Group, out group)
            || !TryField(fields, AchievementStateFields.BeforeRecvCount, out beforeRecvCount)
            || taskId <= 0 || taskId > AchievementGameContracts.MaxSafeInteger
            || group != taskId / 10_000
            || beforeRecvCount != 0)
        {
            reason = "AchievementExpectedEffectsInvalid";
            return false;
        }

        return true;
    }

    private static bool TryField(IReadOnlyList<DomainField> fields, string name, out long value)
    {
        value = 0;
        var matches = fields.Where(field => field.Name == name).ToArray();
        if (matches.Length != 1 || matches[0].Value is not IntegerValue integer)
        {
            return false;
        }

        value = integer.Value;
        return true;
    }

    private static void RequireTaskId(long taskId)
    {
        if (taskId <= 0 || taskId > AchievementGameContracts.MaxSafeInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(taskId));
        }
    }
}
