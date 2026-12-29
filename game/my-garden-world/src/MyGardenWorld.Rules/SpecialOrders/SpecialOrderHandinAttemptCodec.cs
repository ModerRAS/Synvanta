using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.SpecialOrders;

/// <summary>Strict v1 JSON codec for pure non-video hand-in attempt ledger state. No transport or evidence proof.</summary>
public static class SpecialOrderHandinAttemptCodec
{
    public static string Serialize(SpecialOrderHandinAttemptLedger? ledger)
    {
        if (!SpecialOrderHandinAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid special-order hand-in attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"kind\":").Append(((int)entry.Kind).ToString(CultureInfo.InvariantCulture))
              .Append(",\"npcId\":").Append(entry.Fingerprint.NpcId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"dialogId\":").Append(entry.Fingerprint.DialogId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"finishCount\":").Append(entry.Fingerprint.FinishCount.ToString(CultureInfo.InvariantCulture))
              .Append(",\"cTimeUtcMs\":").Append(entry.Fingerprint.CTimeUtcMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"requiredFlowerIds\":[");
            for (var i = 0; i < entry.Fingerprint.RequiredFlowerIds.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(entry.Fingerprint.RequiredFlowerIds[i].ToString(CultureInfo.InvariantCulture));
            }
            sb.Append("],\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out SpecialOrderHandinAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "special-handin-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "special-handin-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "special-handin-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "special-handin-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "special-handin-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "special-handin-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "special-handin-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "special-handin-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<SpecialOrderHandinAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "special-handin-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new SpecialOrderHandinAttemptLedger(builder.ToImmutable());
            if (!SpecialOrderHandinAttemptRules.IsValid(candidate)) { error = "special-handin-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "special-handin-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out SpecialOrderHandinAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        long attemptId = 0, npcId = 0, dialogId = 0, finishCount = 0, cTimeUtcMs = 0;
        int kind = 0, phase = 0; List<long>? flowerIds = null;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "kind": if (!TryInt(p.Value, out kind)) return false; break;
                case "npcId": if (!TryLong(p.Value, out npcId)) return false; break;
                case "dialogId": if (!TryLong(p.Value, out dialogId)) return false; break;
                case "finishCount": if (!TryLong(p.Value, out finishCount)) return false; break;
                case "cTimeUtcMs": if (!TryLong(p.Value, out cTimeUtcMs)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                case "requiredFlowerIds":
                    if (p.Value.ValueKind != JsonValueKind.Array) return false;
                    flowerIds = new List<long>();
                    foreach (var id in p.Value.EnumerateArray()) { if (!TryLong(id, out var value)) return false; flowerIds.Add(value); }
                    break;
                default: return false;
            }
        }
        if (count != 8 || flowerIds is null) return false;
        var fingerprint = new SpecialOrderFingerprint(npcId, dialogId, finishCount, cTimeUtcMs, flowerIds.ToImmutableArray());
        entry = new SpecialOrderHandinAttemptEntry(attemptId, (SpecialOrderKind)kind, fingerprint, (SpecialOrderHandinAttemptPhase)phase);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}
