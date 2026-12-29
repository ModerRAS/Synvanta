using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.Pearl;

/// <summary>Strict v1 canonical JSON for the pure pearl hire attempt ledger. It proves structure only.</summary>
public static class PearlHireAttemptCodec
{
    public static string Serialize(PearlHireAttemptLedger? ledger)
    {
        if (!PearlHireAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid pearl hire attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"cycleId\":").Append(entry.CycleId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"candidateUid\":").Append(entry.CandidateUid.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out PearlHireAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "pearl-hire-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "pearl-hire-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "pearl-hire-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "pearl-hire-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "pearl-hire-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "pearl-hire-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "pearl-hire-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "pearl-hire-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<PearlHireAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "pearl-hire-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new PearlHireAttemptLedger(builder.ToImmutable());
            if (!PearlHireAttemptRules.IsValid(candidate)) { error = "pearl-hire-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "pearl-hire-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out PearlHireAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, phase = 0; long attemptId = 0, cycleId = 0, candidateUid = 0;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "cycleId": if (!TryLong(p.Value, out cycleId)) return false; break;
                case "candidateUid": if (!TryLong(p.Value, out candidateUid)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                default: return false;
            }
        }
        if (count != 4) return false;
        entry = new(attemptId, cycleId, candidateUid, (PearlHireAttemptPhase)phase);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}