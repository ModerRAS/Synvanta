using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Strict v1 canonical JSON for a pure cyclic-story attempt ledger. It proves structure only.</summary>
public static class CyclicStoryAttemptCodec
{
    public static string Serialize(CyclicStoryAttemptLedger? ledger)
    {
        if (!CyclicStoryAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid cyclic-story attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"batchId\":").Append(entry.Key.BatchId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"periodKey\":").Append(JsonSerializer.Serialize(entry.Key.PeriodKey))
              .Append(",\"orderIdx\":").Append(entry.Key.OrderIdx.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out CyclicStoryAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "cyclic-story-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "cyclic-story-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "cyclic-story-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "cyclic-story-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "cyclic-story-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "cyclic-story-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "cyclic-story-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "cyclic-story-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<CyclicStoryAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "cyclic-story-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new CyclicStoryAttemptLedger(builder.ToImmutable());
            if (!CyclicStoryAttemptRules.IsValid(candidate)) { error = "cyclic-story-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "cyclic-story-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out CyclicStoryAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, phase = 0; long attemptId = 0, batchId = 0, orderIdx = 0; string? periodKey = null;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "batchId": if (!TryLong(p.Value, out batchId)) return false; break;
                case "orderIdx": if (!TryLong(p.Value, out orderIdx)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                case "periodKey":
                    if (p.Value.ValueKind != JsonValueKind.String) return false;
                    try { periodKey = p.Value.GetString(); } catch (InvalidOperationException) { return false; }
                    if (periodKey is null) return false;
                    break;
                default: return false;
            }
        }
        if (count != 5 || periodKey is null) return false;
        entry = new CyclicStoryAttemptEntry(attemptId, new CyclicStoryAttemptKey(batchId, periodKey, orderIdx), (CyclicStoryAttemptPhase)phase);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}
