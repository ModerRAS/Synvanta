using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.GardenLand;

public sealed record GardenLandInputRead(bool Known, string? Error, IReadOnlyList<GardenLandInputRow> Rows);

/// <summary>
/// Strict reader for only $usrLandTot.usrLand.landMap into numeric rows. Invalid rows fail the whole read.
/// ISO-like nextTime text is parsed with invariant UTC-assumed semantics; this is not server-time verification.
/// </summary>
public static class GardenLandSyncInputReader
{
    /// <summary>Strict raw JSON entry before materializing JsonNode. Rejects duplicate property names at every depth.</summary>
    public static GardenLandInputRead ReadJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(false, "garden-land-json-empty", []);
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            if (HasDuplicateProperties(document.RootElement)) return new(false, "garden-land-json-duplicate", []);
            return Read(JsonNode.Parse(document.RootElement.GetRawText()));
        }
        catch (System.Text.Json.JsonException) { return new(false, "garden-land-json-invalid", []); }
    }

    private static bool HasDuplicateProperties(System.Text.Json.JsonElement element)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (HasDuplicateProperties(item)) return true;
        }
        return false;
    }

    public static GardenLandInputRead Read(JsonNode? sync)
    {
        if (sync is not JsonObject root || root["$usrLandTot"] is not JsonObject total
            || total["usrLand"] is not JsonObject land || land["landMap"] is not JsonObject map)
            return new(false, "garden-land-map-unavailable", []);
        var rows = new List<GardenLandInputRow>();
        foreach (var pair in map)
        {
            if (!long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var landId) || landId <= 0
                || !string.Equals(landId.ToString(CultureInfo.InvariantCulture), pair.Key, StringComparison.Ordinal)
                || pair.Value is not JsonObject row) return new(false, "garden-land-row-invalid", []);
            long? state = null;
            if (row.TryGetPropertyValue("state", out var stateNode) && stateNode is not null)
            {
                if (!TryNonNegativeLong(stateNode, out var parsedState)) return new(false, "garden-land-row-invalid", []);
                state = parsedState;
            }
            long? next = null;
            if (state == GardenLandStateRules.TimedState && row.TryGetPropertyValue("nextTime", out var nextNode) && nextNode is not null)
            {
                if (nextNode is JsonValue textValue && textValue.TryGetValue<string>(out var text))
                {
                    if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when))
                    {
                        try { next = when.ToUnixTimeMilliseconds(); }
                        catch (ArgumentOutOfRangeException) { next = null; }
                    }
                }
            }
            rows.Add(new(landId, state, next));
        }
        return new(true, null, rows);
    }

    private static bool TryNonNegativeLong(JsonNode node, out long value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || Math.Truncate(real) != real || real < 0 || real > long.MaxValue) return false;
            value = (long)real; return true;
        }
        if (json.TryGetValue<long>(out value) && value >= 0) return true;
        if (json.TryGetValue<int>(out var small) && small >= 0) { value = small; return true; }
        value = 0; return false;
    }
}
