using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.Cultivation;

/// <summary>
/// Version-1 strict JSON codec for the pure cultivation attempt state. Reading proves shape and invariants only,
/// never authentic settlement, a real account, a clock rollover or permission to dispatch.
/// </summary>
public static class CultivationAttemptCodec
{
    public static string Serialize(CultivationAttemptState? state)
    {
        if (!CultivationAttemptRules.IsValid(state)) throw new ArgumentException("Invalid cultivation attempt state.", nameof(state));
        var s = state!;
        return FormattableString.Invariant(
            $"{{\"version\":1,\"kind\":{(int)s.Kind},\"attemptsToday\":{s.AttemptsToday},\"attemptsThisRound\":{s.AttemptsThisRound},\"pendingFlowerId\":{(s.PendingFlowerId is { } p ? p.ToString(CultureInfo.InvariantCulture) : "null")},\"phase\":{(int)s.Phase}}}");
    }

    public static bool TryDeserialize(string? json, out CultivationAttemptState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "cultivation-attempt-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "cultivation-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0; int? version = null, kind = null, phase = null, today = null, round = null; long? pending = null;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "cultivation-attempt-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version": if (!TryInt(property.Value, out var v)) { error = "cultivation-attempt-schema-invalid"; return false; } version = v; break;
                    case "kind": if (!TryInt(property.Value, out var k)) { error = "cultivation-attempt-schema-invalid"; return false; } kind = k; break;
                    case "attemptsToday": if (!TryInt(property.Value, out var t)) { error = "cultivation-attempt-schema-invalid"; return false; } today = t; break;
                    case "attemptsThisRound": if (!TryInt(property.Value, out var r)) { error = "cultivation-attempt-schema-invalid"; return false; } round = r; break;
                    case "pendingFlowerId": if (!TryNullableLong(property.Value, out pending)) { error = "cultivation-attempt-schema-invalid"; return false; } break;
                    case "phase": if (!TryInt(property.Value, out var p)) { error = "cultivation-attempt-schema-invalid"; return false; } phase = p; break;
                    default: error = "cultivation-attempt-schema-invalid"; return false;
                }
            }
            if (count != 6 || version is null || kind is null || phase is null || today is null || round is null) { error = "cultivation-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "cultivation-attempt-version-unsupported"; return false; }
            if (kind is not (0 or 1) || phase is < 0 or > 5) { error = "cultivation-attempt-schema-invalid"; return false; }
            var candidate = new CultivationAttemptState((CultivationChainKind)kind, today.Value, round.Value, pending, (CultivationAttemptPhase)phase);
            if (!CultivationAttemptRules.IsValid(candidate)) { error = "cultivation-attempt-state-invalid"; return false; }
            state = candidate; return true;
        }
        catch (JsonException) { error = "cultivation-attempt-json-invalid"; return false; }
    }

    private static bool TryInt(JsonElement element, out int value)
    {
        value = default; return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static bool TryNullableLong(JsonElement element, out long? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var parsed)) { value = parsed; return true; }
        return false;
    }
}
