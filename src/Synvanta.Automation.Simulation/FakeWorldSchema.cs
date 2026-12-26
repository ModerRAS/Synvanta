using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

public static class FakeWorldNames
{
    public const string SourceId = "fake-game";
    public const string SchemaId = "fake.world";
    public const string RemoteNamespace = "fake-world";
    public const string AccountBalance = "AccountBalance";
    public const string ItemCount = "ItemCount";
    public const string PlayerLevel = "PlayerLevel";
    public static readonly StateSchemaRef Schema = new(new StateSchemaId(SchemaId), 1);
}

public sealed class FakeWorldSchema : IGameStateSchema
{
    public StateSchemaRef Schema => FakeWorldNames.Schema;

    public bool TryValidateSnapshot(GameState state, out string? validationMessage)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Schema != Schema)
        {
            validationMessage = $"Fake world snapshot schema must be '{Schema.Id.Value}' v{Schema.Version}.";
            return false;
        }

        if (state.Root.Fields.Count != 3)
        {
            validationMessage = "Fake world snapshot must contain exactly AccountBalance, ItemCount, and PlayerLevel.";
            return false;
        }

        foreach (var field in state.Root.Fields)
        {
            if (!IsAllowedField(field.Name))
            {
                validationMessage = $"Unknown fake world field '{field.Name}'.";
                return false;
            }

            if (!TryReadNonNegativeInteger(field.Value, out _))
            {
                validationMessage = $"Fake world field '{field.Name}' must be a non-negative integer.";
                return false;
            }
        }

        foreach (var required in RequiredFields)
        {
            if (!state.Root.Fields.Any(field => string.Equals(field.Name, required, StringComparison.Ordinal)))
            {
                validationMessage = $"Fake world snapshot is missing required field '{required}'.";
                return false;
            }
        }

        validationMessage = null;
        return true;
    }

    public bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage)
    {
        if (!TryGetFieldName(path, out var fieldName))
        {
            validationMessage = $"State path '{path}' is not a writable fake world field.";
            return false;
        }

        if (!TryReadNonNegativeInteger(value, out _))
        {
            validationMessage = $"Fake world field '{fieldName}' must be a non-negative integer.";
            return false;
        }

        validationMessage = null;
        return true;
    }

    public bool TryApplyDelta(
        StatePath path,
        DomainValue current,
        DeltaOperator operation,
        DomainValue operand,
        out DomainValue updatedValue,
        out string? validationMessage)
    {
        updatedValue = null!;
        if (!TryGetFieldName(path, out var fieldName))
        {
            validationMessage = $"State path '{path}' is not a fake world field.";
            return false;
        }

        if (!TryReadNonNegativeInteger(current, out var currentValue))
        {
            validationMessage = $"Current value for '{fieldName}' is not a non-negative integer.";
            return false;
        }

        if (!TryReadNonNegativeInteger(operand, out var operandValue))
        {
            validationMessage = $"Delta operand for '{fieldName}' must be a non-negative integer.";
            return false;
        }

        try
        {
            var result = operation switch
            {
                DeltaOperator.Add => checked(currentValue + operandValue),
                DeltaOperator.Subtract => checked(currentValue - operandValue),
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported delta operator."),
            };
            if (result < 0)
            {
                validationMessage = $"Delta would make '{fieldName}' negative.";
                return false;
            }

            updatedValue = new IntegerValue(result);
            validationMessage = null;
            return true;
        }
        catch (OverflowException)
        {
            validationMessage = $"Delta for '{fieldName}' overflows a 64-bit integer.";
            return false;
        }
    }

    private static readonly string[] RequiredFields =
    [
        FakeWorldNames.AccountBalance,
        FakeWorldNames.ItemCount,
        FakeWorldNames.PlayerLevel,
    ];

    private static bool TryGetFieldName(StatePath path, out string fieldName)
    {
        if (path.Segments.Count == 1
            && path.Segments[0] is FieldSegment field
            && IsAllowedField(field.Name))
        {
            fieldName = field.Name;
            return true;
        }

        fieldName = string.Empty;
        return false;
    }

    private static bool IsAllowedField(string name)
    {
        return name is FakeWorldNames.AccountBalance or FakeWorldNames.ItemCount or FakeWorldNames.PlayerLevel;
    }

    private static bool TryReadNonNegativeInteger(DomainValue value, out long result)
    {
        if (value is IntegerValue integer && integer.Value >= 0)
        {
            result = integer.Value;
            return true;
        }

        result = 0;
        return false;
    }
}
