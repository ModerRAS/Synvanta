using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

/// <summary>Strict version-1 canonical JSON codec for the set of waterwheel bucket failure states.
/// Entries are unique by (dayKey, bucketNo) and each entry must satisfy <see cref="WaterwheelBucketFailureRules.IsValidState"/>.</summary>
public static class WaterwheelBucketFailureCodec
{
    public static string Serialize(ImmutableArray<WaterwheelBucketFailureState> entries)
    {
        if (entries.IsDefault) throw new ArgumentException("Entries array must be initialized.", nameof(entries));
        var seen = new HashSet<(string, long)>();
        foreach (var entry in entries)
        {
            if (entry is null || !WaterwheelBucketFailureRules.IsValidState(entry) || !seen.Add((entry.DayKey, entry.BucketNo)))
                throw new ArgumentException("Invalid waterwheel failure entries.", nameof(entries));
        }
        var array = new JsonArray();
        foreach (var entry in entries)
        {
            array.Add(new JsonObject
            {
                ["dayKey"] = entry.DayKey,
                ["bucketNo"] = entry.BucketNo,
                ["failureCount"] = entry.FailureCount,
                ["retryAfterUnixMs"] = entry.RetryAfterUnixMs is { } retry ? JsonValue.Create(retry) : null,
            });
        }
        return new JsonObject { ["version"] = 1L, ["entries"] = array }.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out ImmutableArray<WaterwheelBucketFailureState> entries, out string? error)
    {
        entries = default; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "waterwheel-failure-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "waterwheel-failure-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var parsed = new List<WaterwheelBucketFailureState>();
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "waterwheel-failure-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                        { error = "waterwheel-failure-schema-invalid"; return false; }
                        break;
                    case "entries":
                        if (property.Value.ValueKind != JsonValueKind.Array) { error = "waterwheel-failure-schema-invalid"; return false; }
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (!TryEntry(item, out var entry)) { error = "waterwheel-failure-schema-invalid"; return false; }
                            parsed.Add(entry!);
                        }
                        break;
                    default: error = "waterwheel-failure-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "waterwheel-failure-schema-invalid"; return false; }
            if (version != 1) { error = "waterwheel-failure-version-unsupported"; return false; }
            var seen = new HashSet<(string, long)>();
            foreach (var entry in parsed)
            {
                if (!WaterwheelBucketFailureRules.IsValidState(entry) || !seen.Add((entry.DayKey, entry.BucketNo)))
                { error = "waterwheel-failure-state-invalid"; return false; }
            }
            entries = parsed.ToImmutableArray();
            return true;
        }
        catch (JsonException) { error = "waterwheel-failure-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out WaterwheelBucketFailureState? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, failureCount = 0; string dayKey = string.Empty; long bucketNo = 0; long? retryAfter = null;
        foreach (var property in item.EnumerateObject())
        {
            count++;
            if (!names.Add(property.Name)) return false;
            switch (property.Name)
            {
                case "dayKey":
                    if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() is not { } parsedDay)
                    { return false; }
                    dayKey = parsedDay;
                    break;
                case "bucketNo":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out bucketNo)) return false;
                    break;
                case "failureCount":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out failureCount)) return false;
                    break;
                case "retryAfterUnixMs":
                    if (property.Value.ValueKind == JsonValueKind.Null) { retryAfter = null; }
                    else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var retry)) { retryAfter = retry; }
                    else { return false; }
                    break;
                default: return false;
            }
        }
        if (count != 4) return false;
        entry = new WaterwheelBucketFailureState(dayKey, bucketNo, failureCount, retryAfter);
        return true;
    }
}