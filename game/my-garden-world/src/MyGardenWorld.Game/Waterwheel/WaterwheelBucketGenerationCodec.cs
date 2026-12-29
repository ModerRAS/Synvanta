using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

/// <summary>Strict version-1 canonical JSON codec for one waterwheel bucket generation state.</summary>
public static class WaterwheelBucketGenerationCodec
{
    public static string Serialize(WaterwheelBucketGenerationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!IsValid(state)) throw new ArgumentException("Invalid waterwheel bucket generation state.", nameof(state));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["dayKey"] = state.DayKey,
            ["storedBucketCount"] = state.StoredBucketCount,
            ["nextGenerationAtUnixMs"] = state.NextGenerationAtUnixMs is { } next ? JsonValue.Create(next) : null,
            ["lastObservedAtUnixMs"] = state.LastObservedAtUnixMs,
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out WaterwheelBucketGenerationState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "waterwheel-generation-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "waterwheel-generation-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0;
            string? dayKey = null; long storedBucketCount = 0, lastObservedAtUnixMs = 0; long? nextGenerationAtUnixMs = null;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "waterwheel-generation-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                        { error = "waterwheel-generation-schema-invalid"; return false; }
                        break;
                    case "dayKey":
                        if (property.Value.ValueKind != JsonValueKind.String) { error = "waterwheel-generation-schema-invalid"; return false; }
                        dayKey = property.Value.GetString();
                        break;
                    case "storedBucketCount":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out storedBucketCount))
                        { error = "waterwheel-generation-schema-invalid"; return false; }
                        break;
                    case "nextGenerationAtUnixMs":
                        if (property.Value.ValueKind == JsonValueKind.Null) { nextGenerationAtUnixMs = null; }
                        else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var next)) { nextGenerationAtUnixMs = next; }
                        else { error = "waterwheel-generation-schema-invalid"; return false; }
                        break;
                    case "lastObservedAtUnixMs":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out lastObservedAtUnixMs))
                        { error = "waterwheel-generation-schema-invalid"; return false; }
                        break;
                    default: error = "waterwheel-generation-schema-invalid"; return false;
                }
            }
            if (count != 5 || version != 1 || dayKey is null) { error = "waterwheel-generation-schema-invalid"; return false; }
            var candidate = new WaterwheelBucketGenerationState(dayKey, storedBucketCount, nextGenerationAtUnixMs, lastObservedAtUnixMs);
            if (!IsValid(candidate)) { error = "waterwheel-generation-state-invalid"; return false; }
            state = candidate;
            return true;
        }
        catch (JsonException) { error = "waterwheel-generation-json-invalid"; return false; }
    }

    public static bool IsValid(WaterwheelBucketGenerationState? state)
    {
        if (state is null || state.DayKey.Length != 10
            || !DateOnly.TryParseExact(state.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || state.StoredBucketCount < 0 || state.LastObservedAtUnixMs <= 0) return false;
        return state.NextGenerationAtUnixMs is null || state.NextGenerationAtUnixMs.Value > state.LastObservedAtUnixMs;
    }
}