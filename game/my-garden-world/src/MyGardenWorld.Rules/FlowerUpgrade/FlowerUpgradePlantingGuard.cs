using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Read-only seed-stock/planted availability precondition. Missing state is unknown and denied, never zero/false.</summary>
public sealed record FlowerUpgradePlantingGuardReport(
    bool Passed,
    string Reason,
    bool StockKnown,
    long? StockCount,
    bool EnoughStock,
    bool PlantedKnown,
    bool Planted);

public static class FlowerUpgradePlantingGuard
{
    public static FlowerUpgradePlantingGuardReport Evaluate(JsonNode? syncValue, long flowerId, long currentLevel)
    {
        if (flowerId <= 0 || currentLevel <= 0) return Fail("flower-upgrade-input-invalid", false, null, false, false);
        var inventory = FlowerUpgradeInventoryReader.Read(syncValue, [flowerId]);
        var stockKnown = inventory.BagKnown && inventory.ItemCounts.TryGetValue(flowerId, out var stock);
        var enoughStock = stockKnown && inventory.ItemCounts[flowerId] > 0;
        var (plantedKnown, planted) = ReadPlanted(syncValue, flowerId);
        if (currentLevel == 1)
        {
            if (!stockKnown) return new(false, "flower-upgrade-stock-unknown", false, null, false, plantedKnown, planted);
            return new(enoughStock, enoughStock ? "flower-upgrade-planting-stock-preconditions-pass" : "flower-upgrade-stock-insufficient",
                true, inventory.ItemCounts[flowerId], enoughStock, plantedKnown, planted);
        }
        if (enoughStock)
            return new(true, "flower-upgrade-planting-stock-preconditions-pass", true, inventory.ItemCounts[flowerId], true, plantedKnown, planted);
        if (!plantedKnown)
            return new(false, "flower-upgrade-planted-state-unknown", stockKnown, stockKnown ? inventory.ItemCounts[flowerId] : null, false, false, false);
        if (planted)
            return new(true, "flower-upgrade-planting-stock-preconditions-pass", stockKnown, stockKnown ? inventory.ItemCounts[flowerId] : null, false, true, true);
        return new(false, "flower-upgrade-stock-insufficient", stockKnown, stockKnown ? inventory.ItemCounts[flowerId] : null, false, true, false);
    }

    private static (bool Known, bool Planted) ReadPlanted(JsonNode? syncValue, long flowerId)
    {
        if (syncValue is not JsonObject root || root["$usrLandTot"] is not JsonObject landTot
            || landTot["usrLand"] is not JsonObject usrLand || usrLand["landMap"] is not JsonObject map)
            return (false, false);
        var planted = false;
        foreach (var pair in map)
        {
            if (pair.Value is not JsonObject land) return (false, false);
            if (!land.TryGetPropertyValue("state", out var stateNode) || stateNode is null) continue;
            if (!TryNonNegativeLong(stateNode, out var state)) return (false, false);
            if (state == 0) continue;
            JsonNode? plantedNode = null;
            foreach (var name in new[] { "flowerId", "flwId", "iid" })
                if (land.TryGetPropertyValue(name, out var candidate) && candidate is not null) { plantedNode = candidate; break; }
            if (!TryNonNegativeLong(plantedNode, out var plantedId) || plantedId <= 0) return (false, false);
            if (plantedId == flowerId) planted = true;
        }
        return (true, planted);
    }

    private static bool TryNonNegativeLong(JsonNode? node, out long value)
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
        return false;
    }

    private static FlowerUpgradePlantingGuardReport Fail(string reason, bool stockKnown, long? stock, bool enoughStock, bool plantedKnown) =>
        new(false, reason, stockKnown, stock, enoughStock, plantedKnown, false);
}
