using System.Text.Json;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

/// <summary>Maps the fictional adapter's raw wire JSON to the generic normalized observation contract.</summary>
public sealed class FakeWorldNormalizer : IObservationNormalizer
{
    private static readonly SourceId NormalizedSource = new(FakeWorldNames.SourceId);
    private static readonly NormalizerRef NormalizerId = new("fake.normalizer", 1);

    public SourceId Source => NormalizedSource;

    public NormalizerRef Normalizer => NormalizerId;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
        {
            throw new NormalizationException($"The fake world normalizer does not handle source '{envelope.Source.Value}'.");
        }

        if (!string.Equals(envelope.Payload.ContentType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            throw new NormalizationException($"Expected application/json raw payload, got '{envelope.Payload.ContentType}'.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(envelope.Payload.Bytes);
        }
        catch (JsonException exception)
        {
            throw new NormalizationException("Fake wire payload is not valid JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("updates", out var updatesElement)
                || updatesElement.ValueKind != JsonValueKind.Array)
            {
                throw new NormalizationException("Fake wire payload must be an object containing an 'updates' array.");
            }

            var updates = new List<NormalizedUpdate>();
            foreach (var element in updatesElement.EnumerateArray())
            {
                updates.Add(ParseUpdate(element, envelope.RemotePosition?.Namespace));
            }

            if (updates.Count == 0)
            {
                throw new NormalizationException("Fake wire payload must contain at least one update.");
            }

            return new NormalizedObservation(FakeWorldNames.Schema, envelope.RemotePosition, updates, NormalizerId);
        }
    }

    private static NormalizedUpdate ParseUpdate(JsonElement element, string? remoteNamespace)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("op", out var opElement)
            || opElement.ValueKind != JsonValueKind.String)
        {
            throw new NormalizationException("Each fake wire update must be an object with a string 'op'.");
        }

        return opElement.GetString() switch
        {
            "snapshot" => ParseSnapshot(element),
            "set" => ParseAbsoluteSet(element, remoteNamespace),
            "delta" => ParseRelativeDelta(element, remoteNamespace),
            "event" => ParseEvent(element),
            var op => throw new NormalizationException($"Unsupported fake wire update op '{op}'."),
        };
    }

    private static FullSnapshot ParseSnapshot(JsonElement element)
    {
        if (!element.TryGetProperty("state", out var stateElement) || stateElement.ValueKind != JsonValueKind.Object)
        {
            throw new NormalizationException("Snapshot update requires a 'state' object.");
        }

        var fields = new List<DomainField>
        {
            ReadStateField(stateElement, "accountBalance", FakeWorldNames.AccountBalance),
            ReadStateField(stateElement, "itemCount", FakeWorldNames.ItemCount),
            ReadStateField(stateElement, "playerLevel", FakeWorldNames.PlayerLevel),
        };

        if (stateElement.EnumerateObject().Count() != 3)
        {
            throw new NormalizationException("Snapshot state must contain exactly accountBalance, itemCount, and playerLevel.");
        }

        return new FullSnapshot(new GameState(FakeWorldNames.Schema, new ObjectValue(fields)));
    }

    private static DomainField ReadStateField(JsonElement stateElement, string wireName, string domainName)
    {
        if (!stateElement.TryGetProperty(wireName, out var valueElement) || !valueElement.TryGetInt64(out var value))
        {
            throw new NormalizationException($"Snapshot state field '{wireName}' must be a 64-bit integer.");
        }

        return new DomainField(domainName, new IntegerValue(value));
    }

    private static AbsoluteSet ParseAbsoluteSet(JsonElement element, string? remoteNamespace)
    {
        var fieldName = ReadFieldName(element);
        var value = ReadInt64(element, "value");
        RemotePosition? expectedBase = null;
        if (element.TryGetProperty("expectedBase", out var expectedElement) && expectedElement.ValueKind != JsonValueKind.Null)
        {
            if (expectedElement.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(expectedElement.GetString()))
            {
                throw new NormalizationException("Set update 'expectedBase' must be a non-empty string when present.");
            }

            expectedBase = new RemotePosition(remoteNamespace ?? FakeWorldNames.RemoteNamespace, expectedElement.GetString()!);
        }

        return new AbsoluteSet(StatePath.ForField(fieldName), new IntegerValue(value), expectedBase);
    }

    private static RelativeDelta ParseRelativeDelta(JsonElement element, string? remoteNamespace)
    {
        var fieldName = ReadFieldName(element);
        var operand = ReadInt64(element, "operand");
        if (!element.TryGetProperty("operator", out var operatorElement) || operatorElement.ValueKind != JsonValueKind.String)
        {
            throw new NormalizationException("Delta update requires a string 'operator'.");
        }

        var operation = operatorElement.GetString() switch
        {
            "add" => DeltaOperator.Add,
            "subtract" => DeltaOperator.Subtract,
            var other => throw new NormalizationException($"Unsupported delta operator '{other}'."),
        };

        if (!element.TryGetProperty("requiredBase", out var baseElement)
            || baseElement.ValueKind != JsonValueKind.String
            || string.IsNullOrEmpty(baseElement.GetString()))
        {
            throw new NormalizationException("Delta update requires a non-empty string 'requiredBase'.");
        }

        return new RelativeDelta(
            StatePath.ForField(fieldName),
            operation,
            new IntegerValue(operand),
            new RemotePosition(remoteNamespace ?? FakeWorldNames.RemoteNamespace, baseElement.GetString()!));
    }

    private static EventUpdate ParseEvent(JsonElement element)
    {
        if (!element.TryGetProperty("eventType", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
        {
            throw new NormalizationException("Event update requires a string 'eventType'.");
        }

        var fields = new List<DomainField>();
        if (element.TryGetProperty("data", out var dataElement) && dataElement.ValueKind != JsonValueKind.Null)
        {
            if (dataElement.ValueKind != JsonValueKind.Object)
            {
                throw new NormalizationException("Event update 'data' must be an object when present.");
            }

            foreach (var property in dataElement.EnumerateObject())
            {
                fields.Add(new DomainField(property.Name, ParseEventValue(property.Value)));
            }
        }

        return new EventUpdate(
            typeElement.GetString()!,
            new DomainContractRef("fake.event", 1),
            new DomainObject(new DomainContractRef("fake.event.data", 1), new ObjectValue(fields)));
    }

    private static DomainValue ParseEventValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Null => new NullValue(),
            JsonValueKind.True => new BoolValue(true),
            JsonValueKind.False => new BoolValue(false),
            JsonValueKind.String => new TextValue(value.GetString()!),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => new IntegerValue(integer),
            JsonValueKind.Number when value.TryGetDecimal(out var decimalValue) => new DecimalValue(decimalValue),
            _ => throw new NormalizationException($"Unsupported fake event value kind '{value.ValueKind}'."),
        };
    }

    private static string ReadFieldName(JsonElement element)
    {
        if (!element.TryGetProperty("field", out var fieldElement) || fieldElement.ValueKind != JsonValueKind.String)
        {
            throw new NormalizationException("Set and delta updates require a string 'field'.");
        }

        return fieldElement.GetString() switch
        {
            "accountBalance" => FakeWorldNames.AccountBalance,
            "itemCount" => FakeWorldNames.ItemCount,
            "playerLevel" => FakeWorldNames.PlayerLevel,
            var other => throw new NormalizationException($"Unknown fake world field '{other}'."),
        };
    }

    private static long ReadInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || !property.TryGetInt64(out var value))
        {
            throw new NormalizationException($"Fake wire update requires a 64-bit integer '{propertyName}'.");
        }

        return value;
    }
}
