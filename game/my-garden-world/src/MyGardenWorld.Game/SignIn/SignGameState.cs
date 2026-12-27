using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Schema for the narrow sign-in projection. Only whole snapshots are supported; partial deltas are rejected.</summary>
public sealed class SignGameSchema : IGameStateSchema
{
    private static readonly string[] ExpectedFields =
    [
        SignStateFields.DoneCount,
        SignStateFields.PatchesCount,
        SignStateFields.LastSignUnixMs,
        SignStateFields.GradeRecord,
    ];

    public StateSchemaRef Schema => SignGameContracts.StateSchema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        if (state is null)
        {
            validationMessage = "Snapshot state is required.";
            return false;
        }

        if (state.Schema != Schema)
        {
            validationMessage = "The snapshot uses a different game state schema.";
            return false;
        }

        var fields = state.Root.Fields;
        if (fields.Count != ExpectedFields.Length)
        {
            validationMessage = "The sign snapshot must contain exactly four fields.";
            return false;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (!ExpectedFields.Contains(field.Name, StringComparer.Ordinal) || !names.Add(field.Name))
            {
                validationMessage = "The sign snapshot contains an unknown or duplicate field.";
                return false;
            }
        }

        if (!TryFind(fields, SignStateFields.DoneCount, out var doneCount)
            || !IsNonNegativeInteger(doneCount)
            || !TryFind(fields, SignStateFields.PatchesCount, out var patchesCount)
            || patchesCount is not IntegerValue { Value: var patchValue }
            || patchValue < 0
            || patchValue > int.MaxValue
            || !TryFind(fields, SignStateFields.LastSignUnixMs, out var lastSign)
            || (lastSign is not NullValue && !IsNonNegativeInteger(lastSign))
            || !TryFind(fields, SignStateFields.GradeRecord, out var gradeRecord)
            || !IsValidGradeRecord(gradeRecord))
        {
            validationMessage = "The sign snapshot fields have invalid types or ranges.";
            return false;
        }

        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        if (path is not null && path.Segments.Count == 1 && path.Segments[0] is FieldSegment field)
        {
            var valid = field.Name switch
            {
                SignStateFields.DoneCount => IsNonNegativeInteger(value),
                SignStateFields.PatchesCount => value is IntegerValue { Value: >= 0 and <= int.MaxValue },
                SignStateFields.LastSignUnixMs => value is NullValue || IsNonNegativeInteger(value),
                SignStateFields.GradeRecord => IsValidGradeRecord(value),
                _ => false,
            };
            if (valid)
            {
                validationMessage = null;
                return true;
            }
        }

        validationMessage = "Only the four validated top-level sign fields are accepted.";
        return false;
    }

    public bool TryApplyDelta(StatePath path, DomainValue current, DeltaOperator operation, DomainValue operand, out DomainValue updatedValue, out string? validationMessage)
    {
        updatedValue = null!;
        validationMessage = "The sign projection accepts whole snapshots only; deltas are not supported.";
        return false;
    }

    private static bool TryFind(IReadOnlyList<DomainField> fields, string name, out DomainValue value)
    {
        foreach (var field in fields)
        {
            if (string.Equals(field.Name, name, StringComparison.Ordinal))
            {
                value = field.Value;
                return true;
            }
        }

        value = null!;
        return false;
    }

    private static bool IsNonNegativeInteger(DomainValue value) => value is IntegerValue { Value: >= 0 };

    private static bool IsValidGradeRecord(DomainValue value)
    {
        if (value is NullValue)
        {
            return true;
        }

        if (value is not ListValue list)
        {
            return false;
        }

        foreach (var item in list.Items)
        {
            if (item is not IntegerValue { Value: >= 0 and <= int.MaxValue })
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Maps between the typed sign ledger and the engine's domain values.</summary>
public static class SignGameStateMapper
{
    public static GameState ToGameState(SignLedgerSnapshot ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var gradeRecord = ledger.ClaimedGradeIndexes is null
            ? (DomainValue)new NullValue()
            : new ListValue(ledger.ClaimedGradeIndexes.Order().Select(static index => (DomainValue)new IntegerValue(index)).ToArray());
        var lastSign = ledger.LastSign is SignLastSignTime.SignedAt signedAt
            ? (DomainValue)new IntegerValue(signedAt.UnixMilliseconds)
            : new NullValue();

        var state = new GameState(
            SignGameContracts.StateSchema,
            new ObjectValue(
            [
                new DomainField(SignStateFields.DoneCount, new IntegerValue(ledger.DoneCount)),
                new DomainField(SignStateFields.PatchesCount, new IntegerValue(ledger.PatchesCount)),
                new DomainField(SignStateFields.LastSignUnixMs, lastSign),
                new DomainField(SignStateFields.GradeRecord, gradeRecord),
            ]));
        return state;
    }

    public static bool TryToLedger(GameState? state, out SignLedgerSnapshot ledger)
    {
        ledger = null!;
        if (state is null || !new SignGameSchema().TryValidateSnapshot(state, out _))
        {
            return false;
        }

        var fields = state.Root.Fields;
        var doneCount = ((IntegerValue)Find(fields, SignStateFields.DoneCount)).Value;
        var patchesCount = (int)((IntegerValue)Find(fields, SignStateFields.PatchesCount)).Value;
        SignLastSignTime? lastSign = Find(fields, SignStateFields.LastSignUnixMs) is IntegerValue { Value: var unixMs }
            ? new SignLastSignTime.SignedAt(unixMs)
            : null;
        HashSet<int>? gradeRecord = Find(fields, SignStateFields.GradeRecord) is ListValue list
            ? list.Items.Select(static item => (int)((IntegerValue)item).Value).ToHashSet()
            : null;

        ledger = new SignLedgerSnapshot(doneCount, patchesCount, lastSign, gradeRecord);
        return true;
    }

    private static DomainValue Find(IReadOnlyList<DomainField> fields, string name)
    {
        foreach (var field in fields)
        {
            if (string.Equals(field.Name, name, StringComparison.Ordinal))
            {
                return field.Value;
            }
        }

        throw new InvalidOperationException("A validated sign state is missing a required field.");
    }
}
