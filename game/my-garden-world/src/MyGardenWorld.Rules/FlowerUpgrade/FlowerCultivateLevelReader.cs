using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>One authoritative cultivate map level. Costs and guard eligibility are intentionally absent.</summary>
public sealed record FlowerCultivateLevel(long FlowerId, long Level);

public sealed record FlowerCultivateMapReport(
    bool MapKnown,
    string? Error,
    IReadOnlyList<FlowerCultivateLevel> Flowers,
    IReadOnlyList<string> Issues);

/// <summary>Strict reader for canonical cultivateTot.cultivateMap only; aliases are not silently merged.</summary>
public static class FlowerCultivateLevelReader
{
    public static FlowerCultivateMapReport Read(JsonNode? syncValue)
    {
        if (syncValue is not JsonObject root || root["cultivateTot"] is not JsonObject total
            || total["cultivateMap"] is not JsonObject map)
            return new(false, "flower-upgrade-cultivate-map-unavailable", [], []);
        var flowers = new List<FlowerCultivateLevel>();
        var issues = new List<string>();
        var seen = new HashSet<long>();
        foreach (var pair in map)
        {
            if (!long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var keyId) || keyId <= 0)
            { issues.Add("flower-upgrade-cultivate-key-invalid"); continue; }
            if (!seen.Add(keyId)) { issues.Add("flower-upgrade-cultivate-key-duplicate:" + keyId.ToString(CultureInfo.InvariantCulture)); continue; }
            if (pair.Value is not JsonObject row) { issues.Add("flower-upgrade-cultivate-row-invalid:" + keyId.ToString(CultureInfo.InvariantCulture)); continue; }
            if (row.TryGetPropertyValue("flowerId", out var flowerNode) && flowerNode is not null)
            {
                if (!TryPositiveInteger(flowerNode, out var flowerId) || flowerId != keyId)
                { issues.Add("flower-upgrade-cultivate-flower-id-invalid:" + keyId.ToString(CultureInfo.InvariantCulture)); continue; }
            }
            var levels = new List<long>();
            var invalidLevel = false;
            foreach (var name in new[] { "lvl", "level", "lv" })
            {
                if (!row.TryGetPropertyValue(name, out var levelNode) || levelNode is null) continue;
                if (!TryPositiveInteger(levelNode, out var level)) { invalidLevel = true; break; }
                levels.Add(level);
            }
            if (invalidLevel || levels.Count == 0 || levels.Distinct().Count() != 1)
            { issues.Add("flower-upgrade-cultivate-level-invalid:" + keyId.ToString(CultureInfo.InvariantCulture)); continue; }
            flowers.Add(new(keyId, levels[0]));
        }
        return new(true, null, flowers.OrderBy(static row => row.FlowerId).ToArray(), issues);
    }

    private static bool TryPositiveInteger(JsonNode node, out long value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || real <= 0 || Math.Truncate(real) != real || real > long.MaxValue) return false;
            value = (long)real; return true;
        }
        if (json.TryGetValue<long>(out value)) return value > 0;
        if (json.TryGetValue<int>(out var small)) { value = small; return small > 0; }
        return false;
    }
}
