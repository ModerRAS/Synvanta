using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.BenefitBox;

/// <summary>Strict v1 canonical JSON for the pure benefit-box draw attempt ledger. It proves structure only.</summary>
public static class BenefitBoxDrawAttemptCodec
{
    public static string Serialize(BenefitBoxDrawAttemptLedger? ledger)
    {
        if (!BenefitBoxDrawAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid benefit-box draw attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"dayKey\":").Append(JsonSerializer.Serialize(entry.DayKey))
              .Append(",\"drawNo\":").Append(entry.DrawNo.ToString(CultureInfo.InvariantCulture))
              .Append(",\"sentUnixMs\":").Append(entry.SentUnixMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture))
              .Append(",\"rejection\":").Append(entry.Rejection.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out BenefitBoxDrawAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "benefit-box-draw-attempt-empty"; return false; }
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); }
        catch (JsonException) { error = "benefit-box-draw-attempt-malformed-json"; return false; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "benefit-box-draw-attempt-root-not-object"; return false; }
            if (!TryExactKeys(root, "version", "entries")) { error = "benefit-box-draw-attempt-root-fields"; return false; }
            if (!TryInt32(root.GetProperty("version"), out var version) || version != 1) { error = "benefit-box-draw-attempt-version"; return false; }
            var entriesElement = root.GetProperty("entries");
            if (entriesElement.ValueKind != JsonValueKind.Array) { error = "benefit-box-draw-attempt-entries-not-array"; return false; }
            var entries = ImmutableArray.CreateBuilder<BenefitBoxDrawAttemptEntry>();
            foreach (var element in entriesElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) { error = "benefit-box-draw-attempt-entry-not-object"; return false; }
                if (!TryExactKeys(element, "attemptId", "dayKey", "drawNo", "sentUnixMs", "phase", "rejection")) { error = "benefit-box-draw-attempt-entry-fields"; return false; }
                if (!TryLong(element.GetProperty("attemptId"), out var attemptId)) { error = "benefit-box-draw-attempt-attempt-id"; return false; }
                if (!TryString(element.GetProperty("dayKey"), out var dayKey)) { error = "benefit-box-draw-attempt-day-key"; return false; }
                if (!TryLong(element.GetProperty("drawNo"), out var drawNo)) { error = "benefit-box-draw-attempt-draw-no"; return false; }
                if (!TryLong(element.GetProperty("sentUnixMs"), out var sentUnixMs)) { error = "benefit-box-draw-attempt-sent-unix-ms"; return false; }
                if (!TryInt32(element.GetProperty("phase"), out var phase)) { error = "benefit-box-draw-attempt-phase"; return false; }
                if (!TryInt32(element.GetProperty("rejection"), out var rejection)) { error = "benefit-box-draw-attempt-rejection"; return false; }
                if (!Enum.IsDefined(typeof(BenefitBoxDrawAttemptPhase), phase)) { error = "benefit-box-draw-attempt-phase-range"; return false; }
                entries.Add(new BenefitBoxDrawAttemptEntry(attemptId, dayKey, drawNo, sentUnixMs, (BenefitBoxDrawAttemptPhase)phase, rejection));
            }
            var candidate = new BenefitBoxDrawAttemptLedger(entries.ToImmutable());
            if (!BenefitBoxDrawAttemptRules.IsValid(candidate)) { error = "benefit-box-draw-attempt-invalid-ledger"; return false; }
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
