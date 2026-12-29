using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Strict v1 canonical JSON for the pure free-water attempt ledger. It proves structure only.</summary>
public static class FreeWaterAttemptCodec
{
    public static string Serialize(FreeWaterAttemptLedger? ledger)
    {
        if (!FreeWaterAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid free-water attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"dayKey\":").Append(JsonSerializer.Serialize(entry.DayKey))
              .Append(",\"slotIndex\":").Append(entry.SlotIndex.ToString(CultureInfo.InvariantCulture))
              .Append(",\"sentUnixMs\":").Append(entry.SentUnixMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture))
              .Append(",\"rejection\":").Append(entry.Rejection.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out FreeWaterAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "free-water-attempt-empty"; return false; }
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); }
        catch (JsonException) { error = "free-water-attempt-malformed-json"; return false; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "free-water-attempt-root-not-object"; return false; }
            if (!TryExactKeys(root, "version", "entries")) { error = "free-water-attempt-root-fields"; return false; }
            if (!TryInt32(root.GetProperty("version"), out var version) || version != 1) { error = "free-water-attempt-version"; return false; }
            var entriesElement = root.GetProperty("entries");
            if (entriesElement.ValueKind != JsonValueKind.Array) { error = "free-water-attempt-entries-not-array"; return false; }
            var entries = ImmutableArray.CreateBuilder<FreeWaterAttemptEntry>();
            foreach (var element in entriesElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) { error = "free-water-attempt-entry-not-object"; return false; }
                if (!TryExactKeys(element, "attemptId", "dayKey", "slotIndex", "sentUnixMs", "phase", "rejection")) { error = "free-water-attempt-entry-fields"; return false; }
                if (!TryLong(element.GetProperty("attemptId"), out var attemptId)) { error = "free-water-attempt-attempt-id"; return false; }
                if (!TryString(element.GetProperty("dayKey"), out var dayKey)) { error = "free-water-attempt-day-key"; return false; }
                if (!TryLong(element.GetProperty("slotIndex"), out var slotIndex)) { error = "free-water-attempt-slot-index"; return false; }
                if (!TryLong(element.GetProperty("sentUnixMs"), out var sentUnixMs)) { error = "free-water-attempt-sent-unix-ms"; return false; }
                if (!TryInt32(element.GetProperty("phase"), out var phase)) { error = "free-water-attempt-phase"; return false; }
                if (!TryInt32(element.GetProperty("rejection"), out var rejection)) { error = "free-water-attempt-rejection"; return false; }
                if (!Enum.IsDefined(typeof(FreeWaterAttemptPhase), phase)) { error = "free-water-attempt-phase-range"; return false; }
                entries.Add(new FreeWaterAttemptEntry(attemptId, dayKey, slotIndex, sentUnixMs, (FreeWaterAttemptPhase)phase, rejection));
            }
            var candidate = new FreeWaterAttemptLedger(entries.ToImmutable());
            if (!FreeWaterAttemptRules.IsValid(candidate)) { error = "free-water-attempt-invalid-ledger"; return false; }
            ledger = candidate;
            return true;
        }
    }

    private static bool TryExactKeys(JsonElement element, params string[] expected)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name)) return false;
            if (Array.IndexOf(expected, property.Name) < 0) return false;
        }
        return seen.Count == expected.Length;
    }

    private static bool TryString(JsonElement element, out string value) { value = string.Empty; if (element.ValueKind != JsonValueKind.String) return false; value = element.GetString() ?? string.Empty; return true; }
    private static bool TryInt32(JsonElement element, out int value) { value = default; return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value); }
    private static bool TryLong(JsonElement element, out long value) { value = default; return element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value); }
}
