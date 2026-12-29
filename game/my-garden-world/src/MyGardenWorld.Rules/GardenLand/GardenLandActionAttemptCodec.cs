using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.GardenLand;

/// <summary>Strict v1 canonical JSON for the pure garden-land action attempt ledger. It proves structure only.</summary>
public static class GardenLandActionAttemptCodec
{
    public static string Serialize(GardenLandActionAttemptLedger? ledger)
    {
        if (!GardenLandActionAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid garden-land action attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"dayKey\":").Append(JsonSerializer.Serialize(entry.DayKey))
              .Append(",\"action\":").Append(((int)entry.Action).ToString(CultureInfo.InvariantCulture))
              .Append(",\"landId\":").Append(entry.LandId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"flowerId\":").Append(entry.FlowerId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"sentUnixMs\":").Append(entry.SentUnixMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture))
              .Append(",\"rejection\":").Append(entry.Rejection.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out GardenLandActionAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "garden-land-action-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "garden-land-action-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "garden-land-action-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "garden-land-action-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "garden-land-action-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "garden-land-action-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "garden-land-action-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "garden-land-action-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "garden-land-action-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new GardenLandActionAttemptLedger(builder.ToImmutable());
            if (!GardenLandActionAttemptRules.IsValid(candidate)) { error = "garden-land-action-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "garden-land-action-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out GardenLandActionAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, action = 0, phase = 0, rejection = 0; long attemptId = 0, landId = 0, flowerId = 0, sentUnixMs = 0; string? dayKey = null;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "dayKey": if (p.Value.ValueKind != JsonValueKind.String) return false; dayKey = p.Value.GetString(); break;
                case "action": if (!TryInt(p.Value, out action)) return false; break;
                case "landId": if (!TryLong(p.Value, out landId)) return false; break;
                case "flowerId": if (!TryLong(p.Value, out flowerId)) return false; break;
                case "sentUnixMs": if (!TryLong(p.Value, out sentUnixMs)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                case "rejection": if (!TryInt(p.Value, out rejection)) return false; break;
                default: return false;
            }
        }
        if (count != 8 || dayKey is null) return false;
        entry = new(attemptId, dayKey, (GardenLandActionKind)action, landId, flowerId, sentUnixMs, (GardenLandActionAttemptPhase)phase, rejection);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}