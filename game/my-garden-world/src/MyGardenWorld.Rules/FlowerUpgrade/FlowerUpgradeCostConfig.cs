using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>One exact per-flower upgrade from CurrentLevel to the next level. Cooldown/growth fields are excluded.</summary>
public sealed record FlowerUpgradeCostRow(long FlowerId, int CurrentLevel, long GoldCost, long EliteItemId, long EliteCost);

/// <summary>Strict c_flowerLvl upgrade-cost projection. Generic level fallbacks and unknown rows are never guessed.</summary>
public sealed record FlowerUpgradeCostConfig(
    bool Available,
    string? Error,
    int MaxLevel,
    IReadOnlyList<FlowerUpgradeCostRow> UpgradeRows)
{
    public static FlowerUpgradeCostConfig Invalid(string error) => new(false, error, 0, Array.Empty<FlowerUpgradeCostRow>());

    public bool TryGetUpgradeCost(long flowerId, int currentLevel, out FlowerUpgradeCostRow? row)
    {
        row = null;
        if (!Available || flowerId <= 0 || currentLevel <= 0 || currentLevel >= MaxLevel) return false;
        foreach (var candidate in UpgradeRows)
            if (candidate.FlowerId == flowerId && candidate.CurrentLevel == currentLevel) { row = candidate; return true; }
        return false;
    }
}

public static class FlowerUpgradeCostConfigReader
{
    public const string TableName = "c_flowerLvl";

    public static FlowerUpgradeCostConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null) return FlowerUpgradeCostConfig.Invalid("flower-cost-config-table-missing");
            return Create(GameDataTableDecoder.DecodeRows(table, TableName));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return FlowerUpgradeCostConfig.Invalid("flower-cost-config-read-failed");
        }
    }

    public static FlowerUpgradeCostConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        JsonObject? meta = null;
        foreach (var row in rows)
        {
            if (row is null || row["id"] is not JsonValue idValue || !TryLong(idValue, out var id))
                return FlowerUpgradeCostConfig.Invalid("flower-cost-config-row-id-invalid");
            if (id != -1) continue;
            if (meta is not null) return FlowerUpgradeCostConfig.Invalid("flower-cost-config-meta-duplicate");
            meta = row;
        }
        if (meta is null) return FlowerUpgradeCostConfig.Invalid("flower-cost-config-meta-missing");
        if (!TryLong(meta["$lvlMax"], out var maxValue) || maxValue < 1 || maxValue > 99)
            return FlowerUpgradeCostConfig.Invalid("flower-cost-config-max-level-invalid");
        var maxLevel = (int)maxValue;

        var costs = new List<FlowerUpgradeCostRow>();
        var seen = new HashSet<(long FlowerId, int Level)>();
        foreach (var row in rows)
        {
            TryLong(row["id"], out var id);
            if (id == -1) continue;
            if (id <= 0 || id > long.MaxValue / 100) return FlowerUpgradeCostConfig.Invalid("flower-cost-config-row-id-invalid");
            if (row.ContainsKey("fLvl"))
            {
                if (!TryLong(row["fLvl"], out var levelValue) || levelValue < 1 || levelValue > maxLevel
                    || id % 100 != levelValue)
                    return FlowerUpgradeCostConfig.Invalid("flower-cost-config-level-row-inconsistent");
                var flowerId = id / 100;
                if (flowerId <= 0) return FlowerUpgradeCostConfig.Invalid("flower-cost-config-level-row-inconsistent");
                if (!seen.Add((flowerId, (int)levelValue)))
                    return FlowerUpgradeCostConfig.Invalid("flower-cost-config-level-row-duplicate");
                if (!TryLong(row["gldCost"], out var goldCost) || goldCost < 0)
                    return FlowerUpgradeCostConfig.Invalid("flower-cost-config-cost-invalid");
                var level = (int)levelValue;
                if (level == maxLevel)
                {
                    if (goldCost != 0 || row.ContainsKey("lvlUpCost"))
                        return FlowerUpgradeCostConfig.Invalid("flower-cost-config-max-row-invalid");
                    continue;
                }
                if (goldCost <= 0 || row["lvlUpCost"] is not JsonArray { Count: 2 } elite
                    || !TryLong(elite[0], out var eliteItemId) || eliteItemId <= 0
                    || !TryLong(elite[1], out var eliteCost) || eliteCost <= 0)
                    return FlowerUpgradeCostConfig.Invalid("flower-cost-config-cost-invalid");
                costs.Add(new FlowerUpgradeCostRow(flowerId, level, goldCost, eliteItemId, eliteCost));
            }
            else
            {
                if (row.Count != 3 || !row.ContainsKey("gldCost") || !row.ContainsKey("cd")
                    || !TryLong(row["gldCost"], out var baseGold) || baseGold < 0
                    || !TryLong(row["cd"], out var baseCd) || baseCd < 0)
                    return FlowerUpgradeCostConfig.Invalid("flower-cost-config-legacy-base-invalid");
            }
        }
        return new(true, null, maxLevel, costs.OrderBy(static row => row.FlowerId).ThenBy(static row => row.CurrentLevel).ToArray());
    }

    private static bool TryLong(JsonNode? node, out long number)
    {
        number = 0;
        if (node is not JsonValue value) return false;
        if (value.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || Math.Truncate(real) != real || real < long.MinValue || real > long.MaxValue) return false;
            number = (long)real; return true;
        }
        if (value.TryGetValue<long>(out number)) return true;
        if (value.TryGetValue<int>(out var small)) { number = small; return true; }
        return false;
    }
}
