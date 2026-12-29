using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.Pearl;

/// <summary>Strict v1 canonical JSON for the pure pearl daily-free attempt ledger. It proves structure only.</summary>
public static class PearlDailyFreeAttemptCodec
{
    private static readonly HashSet<string> RootFields = new(StringComparer.Ordinal) { "version", "entries" };
    private static readonly HashSet<string> EntryFields = new(StringComparer.Ordinal) { "attemptId", "dayKey", "sentUnixMs", "phase", "rejection" };

    public static string Serialize(PearlDailyFreeAttemptLedger? ledger)
    {
        if (!PearlDailyFreeAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid pearl daily-free attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"dayKey\":").Append(JsonSerializer.Serialize(entry.DayKey))
              .Append(",\"sentUnixMs\":").Append(entry.SentUnixMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture))
              .Append(",\"rejection\":").Append(entry.Rejection.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out PearlDailyFreeAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "pearl-daily-free-attempt-json-empty"; return false; }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); }
        catch (JsonException) { error = "pearl-daily-free-attempt-json-invalid"; return false; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "pearl-daily-free-attempt-json-root"; return false; }
            var rootNames = new HashSet<string>(StringComparer.Ordinal); var rootCount = 0;
            foreach (var property in root.EnumerateObject()) { rootCount++; rootNames.Add(property.Name); }
            if (rootCount != 2 || !rootNames.SetEquals(RootFields)) { error = "pearl-daily-free-attempt-json-root"; return false; }
            if (!TryInt(root, "version", out var version) || version != 1) { error = "pearl-daily-free-attempt-json-version"; return false; }
            if (!root.TryGetProperty("entries", out var entriesElement) || entriesElement.ValueKind != JsonValueKind.Array)
            { error = "pearl-daily-free-attempt-json-entries"; return false; }
            var entries = ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
            foreach (var element in entriesElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) { error = "pearl-daily-free-attempt-json-entry"; return false; }
                var entryNames = new HashSet<string>(StringComparer.Ordinal); var entryCount = 0;
                foreach (var property in element.EnumerateObject()) { entryCount++; entryNames.Add(property.Name); }
                if (entryCount != 5 || !entryNames.SetEquals(EntryFields)) { error = "pearl-daily-free-attempt-json-entry"; return false; }
                if (!TryLong(element, "attemptId", out var attemptId) || !TryString(element, "dayKey", out var dayKey)
                    || !TryLong(element, "sentUnixMs", out var sentUnixMs) || !TryInt(element, "phase", out var phase)
                    || !TryInt(element, "rejection", out var rejection))
                { error = "pearl-daily-free-attempt-json-entry-fields"; return false; }
                if (phase is < 0 or > (int)PearlDailyFreeAttemptPhase.Rejected) { error = "pearl-daily-free-attempt-json-phase"; return false; }
                entries.Add(new PearlDailyFreeAttemptEntry(attemptId, dayKey, sentUnixMs, (PearlDailyFreeAttemptPhase)phase, rejection));
            }
            var candidate = new PearlDailyFreeAttemptLedger(entries.ToImmutable());
            if (!PearlDailyFreeAttemptRules.IsValid(candidate)) { error = "pearl-daily-free-attempt-json-invalid-ledger"; return false; }
            ledger = candidate; return true;
        }
    }

    private static bool TryString(JsonElement e, string name, out string value)
    { value = default!; return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && (value = p.GetString()!) is not null; }
    private static bool TryInt(JsonElement e, string name, out int value) { value = default; return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, string name, out long value) { value = default; return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out value); }
}
