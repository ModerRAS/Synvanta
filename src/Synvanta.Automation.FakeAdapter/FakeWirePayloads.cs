using System.Text.Json;

namespace Synvanta.Automation.FakeAdapter;

/// <summary>Builders for the fictional adapter's raw JSON wire payloads. Simulation parses them independently.</summary>
public static class FakeWirePayloads
{
    public static string Updates(params string[] updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        if (updates.Length == 0)
        {
            throw new ArgumentException("At least one update is required.", nameof(updates));
        }

        if (updates.Any(static update => string.IsNullOrWhiteSpace(update)))
        {
            throw new ArgumentException("Updates must not be null or whitespace.", nameof(updates));
        }

        return "{\"updates\":[" + string.Join(',', updates) + "]}";
    }

    public static string SnapshotUpdate(FakeWorldState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var payload = new Dictionary<string, object?>
        {
            ["op"] = "snapshot",
            ["state"] = new Dictionary<string, object?>
            {
                ["accountBalance"] = state.AccountBalance,
                ["itemCount"] = state.ItemCount,
                ["playerLevel"] = state.PlayerLevel,
            },
        };
        return JsonSerializer.Serialize(payload);
    }

    public static string SetUpdate(FakeWorldField field, long value, string? expectedBase = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["op"] = "set",
            ["field"] = WireName(field),
            ["value"] = value,
        };
        if (expectedBase is not null)
        {
            payload["expectedBase"] = expectedBase;
        }

        return JsonSerializer.Serialize(payload);
    }

    public static string DeltaUpdate(
        FakeWorldField field,
        FakeDeltaOperation operation,
        long operand,
        string requiredBase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredBase);
        var payload = new Dictionary<string, object?>
        {
            ["op"] = "delta",
            ["field"] = WireName(field),
            ["operator"] = operation == FakeDeltaOperation.Add ? "add" : "subtract",
            ["operand"] = operand,
            ["requiredBase"] = requiredBase,
        };
        return JsonSerializer.Serialize(payload);
    }

    public static string EventUpdate(string eventType, IReadOnlyDictionary<string, object?>? data = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        var payload = new Dictionary<string, object?>
        {
            ["op"] = "event",
            ["eventType"] = eventType,
            ["data"] = data ?? new Dictionary<string, object?>(),
        };
        return JsonSerializer.Serialize(payload);
    }

    private static string WireName(FakeWorldField field)
    {
        return field switch
        {
            FakeWorldField.AccountBalance => "accountBalance",
            FakeWorldField.ItemCount => "itemCount",
            FakeWorldField.PlayerLevel => "playerLevel",
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown fake world field."),
        };
    }
}
