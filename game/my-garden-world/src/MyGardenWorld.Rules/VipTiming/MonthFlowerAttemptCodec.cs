using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.VipTiming;

/// <summary>
/// Version 1 strict JSON codec for the pure month-flower attempt state. Reading proves only JSON shape and
/// state invariants, never that a confirmed outcome or a consumed attempt is authentic.
/// </summary>
public static class MonthFlowerAttemptCodec
{
    public static string Serialize(MonthFlowerAttemptState? state)
    {
        if (!MonthFlowerAttemptRules.IsValid(state)) throw new ArgumentException("Invalid month-flower attempt state.", nameof(state));
        var s = state!;
        return FormattableString.Invariant(
            $"{{\"version\":1,\"attemptsThisCycle\":{s.AttemptsThisCycle},\"confirmedFlowerId\":{(s.ConfirmedFlowerId is { } c ? c.ToString(CultureInfo.InvariantCulture) : "null")},\"pendingFlowerId\":{(s.PendingFlowerId is { } p ? p.ToString(CultureInfo.InvariantCulture) : "null")},\"pendingPhase\":{(int)s.PendingPhase}}}");
    }

    public static bool TryDeserialize(string? json, out MonthFlowerAttemptState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "month-flower-attempt-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "month-flower-attempt-schema-invalid"; return false; }
            int count = 0; int? version = null;
            var names = new HashSet<string>(StringComparer.Ordinal);
            JsonElement attempts = default, confirmed = default, pending = default, phase = default;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "month-flower-attempt-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version": version = ReadInt(property.Value); break;
                    case "attemptsThisCycle": attempts = property.Value; break;
                    case "confirmedFlowerId": confirmed = property.Value; break;
                    case "pendingFlowerId": pending = property.Value; break;
                    case "pendingPhase": phase = property.Value; break;
                    default: error = "month-flower-attempt-schema-invalid"; return false;
                }
            }
            if (count != 5 || version is null) { error = "month-flower-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "month-flower-attempt-version-unsupported"; return false; }
            if (!TryInt(attempts, out var attemptsCount) || !TryNullableLong(confirmed, out var confirmedId) || !TryNullableLong(pending, out var pendingId)
                || !TryInt(phase, out var phaseNumber) || phaseNumber is < 0 or > 3) { error = "month-flower-attempt-schema-invalid"; return false; }
            var candidate = new MonthFlowerAttemptState(attemptsCount, confirmedId, pendingId, (MonthFlowerPendingPhase)phaseNumber);
            if (!MonthFlowerAttemptRules.IsValid(candidate)) { error = "month-flower-attempt-state-invalid"; return false; }
            state = candidate; return true;
        }
        catch (JsonException) { error = "month-flower-attempt-json-invalid"; return false; }
    }

    private static int? ReadInt(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Number) throw new JsonException();
        if (element.TryGetInt32(out var value)) return value;
        throw new JsonException();
    }

    private static bool TryInt(JsonElement element, out int value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static bool TryNullableLong(JsonElement element, out long? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var parsed)) { value = parsed; return true; }
        return false;
    }
}
