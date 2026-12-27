using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Converts between the generic domain values and the two whitelisted sign commands.</summary>
public static class SignGameValues
{
    public static DomainObject CreateArguments(SignCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var fields = command.Kind switch
        {
            SignActionKind.DailySign => new[] { new DomainField(SignStateFields.PatchDay, new NullValue()) },
            SignActionKind.GradeReward => new[] { new DomainField(SignStateFields.GradeIdx, new IntegerValue(command.GradeIndex!.Value)) },
            _ => throw new ArgumentOutOfRangeException(nameof(command), "Unknown sign action kind."),
        };
        return new DomainObject(SignGameContracts.ArgumentContract, new ObjectValue(fields));
    }

    public static ActionType ActionTypeOf(SignCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Kind switch
        {
            SignActionKind.DailySign => SignGameContracts.DailySignAction,
            SignActionKind.GradeReward => SignGameContracts.GradeRewardAction,
            _ => throw new ArgumentOutOfRangeException(nameof(command), "Unknown sign action kind."),
        };
    }

    public static string EffectKindOf(SignCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Kind switch
        {
            SignActionKind.DailySign => SignGameContracts.DailyEffectKind,
            SignActionKind.GradeReward => SignGameContracts.GradeEffectKind,
            _ => throw new ArgumentOutOfRangeException(nameof(command), "Unknown sign action kind."),
        };
    }

    public static ExpectedEffects CreateExpectedEffects(SignCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new ExpectedEffects(
            SignGameContracts.EffectContract,
            [new ExpectedEffect(EffectKindOf(command), CreateArguments(command))]);
    }

    public static bool TryInferCommand(DomainObject? arguments, out SignCommand? command, out string? reason)
    {
        command = null;
        reason = null;
        if (arguments is null
            || arguments.Contract != SignGameContracts.ArgumentContract
            || arguments.Values.Fields.Count != 1)
        {
            reason = "SignArgumentsShapeInvalid";
            return false;
        }

        var field = arguments.Values.Fields[0];
        if (field.Name == SignStateFields.PatchDay)
        {
            return TryReadCommand(SignGameContracts.DailySignAction, arguments, out command, out reason);
        }

        if (field.Name == SignStateFields.GradeIdx)
        {
            return TryReadCommand(SignGameContracts.GradeRewardAction, arguments, out command, out reason);
        }

        reason = "UnknownSignArguments";
        return false;
    }

    public static bool TryReadCommand(
        ActionType actionType,
        DomainObject? arguments,
        out SignCommand? command,
        out string? reason)
    {
        command = null;
        reason = null;
        if (arguments is null)
        {
            reason = "SignArgumentsMissing";
            return false;
        }

        if (arguments.Contract != SignGameContracts.ArgumentContract || arguments.Values.Fields.Count != 1)
        {
            reason = "SignArgumentsShapeInvalid";
            return false;
        }

        var field = arguments.Values.Fields[0];
        if (actionType == SignGameContracts.DailySignAction)
        {
            if (field.Name != SignStateFields.PatchDay || field.Value is not NullValue)
            {
                reason = "PaidMakeupOrUnknownDailyArguments";
                return false;
            }

            command = SignCommand.FreeDailySign();
            return true;
        }

        if (actionType == SignGameContracts.GradeRewardAction)
        {
            if (field.Name != SignStateFields.GradeIdx
                || field.Value is not IntegerValue { Value: var raw }
                || raw < 0
                || raw > int.MaxValue)
            {
                reason = "GradeRewardIndexInvalid";
                return false;
            }

            command = SignCommand.GradeReward((int)raw);
            return true;
        }

        reason = "UnknownSignActionType";
        return false;
    }
}
