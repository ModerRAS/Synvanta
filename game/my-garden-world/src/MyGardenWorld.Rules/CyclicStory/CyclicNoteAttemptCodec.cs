using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Strict canonical JSON for a pure cyclic-note reward attempt ledger. V1 excludes Abandoned; V2 is required
/// for ledgers containing the explicit Abandoned terminal. Structure only, no RPC or receipt.</summary>
public static class CyclicNoteAttemptCodec
{
    public static string Serialize(CyclicNoteAttemptLedger? ledger)
    {
        if (!CyclicNoteAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid cyclic-note attempt ledger.", nameof(ledger));
        var version = ledger!.Entries.Any(e => e.Phase == CyclicNoteAttemptPhase.Abandoned) ? 2 : 1;
        var sb = new StringBuilder("{\"version\":").Append(version.ToString(CultureInfo.InvariantCulture)).Append(",\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"batchId\":").Append(entry.Key.BatchId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"periodKey\":").Append(JsonSerializer.Serialize(entry.Key.PeriodKey))
              .Append(",\"taskId\":").Append(entry.Key.TaskId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out CyclicNoteAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "cyclic-note-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "cyclic-note-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "cyclic-note-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "cyclic-note-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "cyclic-note-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "cyclic-note-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "cyclic-note-attempt-schema-invalid"; return false; }
            if (version is not (1 or 2)) { error = "cyclic-note-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<CyclicNoteAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "cyclic-note-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new CyclicNoteAttemptLedger(builder.ToImmutable());
            if (!CyclicNoteAttemptRules.IsValid(candidate)) { error = "cyclic-note-attempt-state-invalid"; return false; }
            if (version == 1 && candidate.Entries.Any(e => e.Phase == CyclicNoteAttemptPhase.Abandoned)) { error = "cyclic-note-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "cyclic-note-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out CyclicNoteAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, phase = 0; long attemptId = 0, batchId = 0, taskId = 0; string? periodKey = null;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "batchId": if (!TryLong(p.Value, out batchId)) return false; break;
                case "taskId": if (!TryLong(p.Value, out taskId)) return false; break;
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
        entry = new CyclicNoteAttemptEntry(attemptId, new CyclicNoteAttemptKey(batchId, periodKey, taskId), (CyclicNoteAttemptPhase)phase);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}
