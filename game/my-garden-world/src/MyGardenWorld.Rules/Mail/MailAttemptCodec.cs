using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.Mail;

/// <summary>Strict v1 canonical JSON for the pure mail attempt ledger. It proves structure only.</summary>
public static class MailAttemptCodec
{
    public static string Serialize(MailAttemptLedger? ledger)
    {
        if (!MailAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid mail attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"msId\":").Append(entry.Key.MsId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"allId\":").Append(entry.Key.AllId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out MailAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "mail-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "mail-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "mail-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "mail-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "mail-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "mail-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "mail-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "mail-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<MailAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "mail-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new MailAttemptLedger(builder.ToImmutable());
            if (!MailAttemptRules.IsValid(candidate)) { error = "mail-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "mail-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out MailAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, phase = 0; long attemptId = 0, msId = 0, allId = 0;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "msId": if (!TryLong(p.Value, out msId)) return false; break;
                case "allId": if (!TryLong(p.Value, out allId)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                default: return false;
            }
        }
        if (count != 4) return false;
        entry = new MailAttemptEntry(attemptId, new MailAttemptKey(msId, allId), (MailAttemptPhase)phase);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}