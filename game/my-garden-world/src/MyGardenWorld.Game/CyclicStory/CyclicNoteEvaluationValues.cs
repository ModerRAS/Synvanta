using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Argument and expected-effect values for the evaluation-only cyclic-note ledger action.
/// Arguments identify one candidate task target; expected effects pin the canonical ledger JSON
/// observed at decision time. Neither value authorizes or performs a reward claim.
/// </summary>
public static class CyclicNoteEvaluationValues
{
    public static DomainObject CreateArguments(long batchId, string periodKey, long taskId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(taskId);
        if (string.IsNullOrWhiteSpace(periodKey)) throw new ArgumentException("Period key must not be empty.", nameof(periodKey));
        return new DomainObject(CyclicNoteEvaluationContracts.ArgumentContract, new ObjectValue([
            new DomainField("batchId", new IntegerValue(batchId)),
            new DomainField("periodKey", new TextValue(periodKey)),
            new DomainField("taskId", new IntegerValue(taskId)),
        ]));
    }

    public static bool TryReadArguments(DomainObject? arguments, out long batchId, out string? periodKey, out long taskId)
    {
        batchId = 0; periodKey = null; taskId = 0;
        if (arguments is null || arguments.Contract != CyclicNoteEvaluationContracts.ArgumentContract
            || arguments.Values is not ObjectValue { Fields.Count: 3 } values) return false;
        var batches = values.Fields.Where(static f => f.Name == "batchId").ToArray();
        var periods = values.Fields.Where(static f => f.Name == "periodKey").ToArray();
        var tasks = values.Fields.Where(static f => f.Name == "taskId").ToArray();
        if (batches.Length != 1 || batches[0].Value is not IntegerValue { Value: > 0 } batch) return false;
        if (periods.Length != 1 || periods[0].Value is not TextValue { Value.Length: > 0 } period || string.IsNullOrWhiteSpace(period.Value)) return false;
        if (tasks.Length != 1 || tasks[0].Value is not IntegerValue { Value: > 0 } task) return false;
        batchId = batch.Value; periodKey = period.Value; taskId = task.Value;
        return true;
    }

    public static bool TryReadArguments(DomainObject? arguments) =>
        TryReadArguments(arguments, out _, out _, out _);

    public static ExpectedEffects CreateExpectedEffects(string ledgerJson)
    {
        ArgumentNullException.ThrowIfNull(ledgerJson);
        if (!CyclicNoteAttemptCodec.TryDeserialize(ledgerJson, out var ledger, out _)
            || CyclicNoteAttemptCodec.Serialize(ledger) != ledgerJson)
            throw new ArgumentException("Expected effects require a canonical cyclic-note ledger JSON.", nameof(ledgerJson));
        var arguments = new DomainObject(CyclicNoteEvaluationContracts.EffectContract, new ObjectValue([
            new DomainField("ledgerJson", new TextValue(ledgerJson)),
        ]));
        return new ExpectedEffects(CyclicNoteEvaluationContracts.EffectContract,
            [new ExpectedEffect(CyclicNoteEvaluationContracts.EffectKind, arguments)]);
    }

    public static bool TryReadExpectedEffects(ExpectedEffects? effects, out string? ledgerJson, out string? reason)
    {
        ledgerJson = null; reason = "CyclicNoteExpectedEffectsInvalid";
        if (effects is null || effects.Contract != CyclicNoteEvaluationContracts.EffectContract || effects.Effects.Count != 1
            || effects.Effects[0].Kind != CyclicNoteEvaluationContracts.EffectKind
            || effects.Effects[0].Arguments.Contract != CyclicNoteEvaluationContracts.EffectContract
            || effects.Effects[0].Arguments.Values is not ObjectValue { Fields.Count: 1 } values) return false;
        var fields = values.Fields.Where(static f => f.Name == "ledgerJson").ToArray();
        if (fields.Length != 1 || fields[0].Value is not TextValue { Value.Length: > 0 } field
            || !CyclicNoteAttemptCodec.TryDeserialize(field.Value, out var ledger, out _)
            || CyclicNoteAttemptCodec.Serialize(ledger) != field.Value) return false;
        ledgerJson = field.Value; reason = null; return true;
    }
}
