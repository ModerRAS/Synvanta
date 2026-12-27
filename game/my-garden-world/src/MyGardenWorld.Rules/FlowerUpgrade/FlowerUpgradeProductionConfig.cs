using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.FlowerUpgrade;

public sealed record FlowerProductionLevel(long FlowerId, int Level, long CropGets, long FrequencyCount, long CycleSeconds);

/// <summary>Strict c_flowerLvl production metrics and c_flower base gold. Costs and guard decisions are separate.</summary>
public sealed record FlowerUpgradeProductionConfig(
    bool Available, string? Error, int MaxLevel, IReadOnlyList<FlowerProductionLevel> Levels, IReadOnlyDictionary<long, long> BaseGoldByFlower)
{
    public static FlowerUpgradeProductionConfig Invalid(string error) =>
        new(false, error, 0, Array.Empty<FlowerProductionLevel>(), new ReadOnlyDictionary<long, long>(new Dictionary<long, long>()));
    public bool TryGetLevel(long flowerId, int level, out FlowerProductionLevel? row) =>
        TryGet(Available, flowerId, level, out row);
    private bool TryGet(bool available, long flowerId, int level, out FlowerProductionLevel? row)
    {
        row = null;
        if (!available || flowerId <= 0 || level < 1 || level > MaxLevel) return false;
        foreach (var candidate in Levels)
            if (candidate.FlowerId == flowerId && candidate.Level == level) { row = candidate; return true; }
        return false;
    }
    public bool TryGetBaseGold(long flowerId, out long gold) { gold = 0; return Available && BaseGoldByFlower.TryGetValue(flowerId, out gold); }
}

public static class FlowerUpgradeProductionConfigReader
{
    public const string LevelTableName = "c_flowerLvl";
    public const string FlowerTableName = "c_flower";

    public static FlowerUpgradeProductionConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var levelTable = GameDataTableDecoder.FindTable(rawStaticConfig, LevelTableName);
            var flowerTable = GameDataTableDecoder.FindTable(rawStaticConfig, FlowerTableName);
            if (levelTable is null) return FlowerUpgradeProductionConfig.Invalid("flower-production-config-level-table-missing");
            if (flowerTable is null) return FlowerUpgradeProductionConfig.Invalid("flower-production-config-flower-table-missing");
            return Create(GameDataTableDecoder.DecodeRows(levelTable, LevelTableName), GameDataTableDecoder.DecodeRows(flowerTable, FlowerTableName));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return FlowerUpgradeProductionConfig.Invalid("flower-production-config-read-failed");
        }
    }

    public static FlowerUpgradeProductionConfig Create(IReadOnlyList<JsonObject> levelRows, IReadOnlyList<JsonObject> flowerRows)
    {
        ArgumentNullException.ThrowIfNull(levelRows); ArgumentNullException.ThrowIfNull(flowerRows);
        var costs = FlowerUpgradeCostConfigReader.Create(levelRows);
        if (!costs.Available) return FlowerUpgradeProductionConfig.Invalid(costs.Error!);
        var levels = new List<FlowerProductionLevel>();
        foreach (var row in levelRows)
        {
            if (!row.ContainsKey("fLvl")) continue;
            if (!TryLong(row["id"], out var id) || !TryLong(row["fLvl"], out var level)
                || !TryLong(row["cropGets"], out var crops) || crops <= 0
                || !TryLong(row["frequencys"], out var frequencies) || frequencies <= 0
                || !TryLong(row["cd"], out var seconds) || seconds <= 0)
                return FlowerUpgradeProductionConfig.Invalid("flower-production-config-metric-invalid");
            levels.Add(new(id / 100, (int)level, crops, frequencies, seconds));
        }
        var gold = new Dictionary<long, long>();
        foreach (var row in flowerRows)
        {
            if (!TryLong(row["id"], out var id) || id == 0) return FlowerUpgradeProductionConfig.Invalid("flower-production-config-flower-id-invalid");
            if (id == -1) continue;
            if (id < -1 || !TryLong(row["gld"], out var gld) || gld <= 0 || !gold.TryAdd(id, gld))
                return FlowerUpgradeProductionConfig.Invalid("flower-production-config-gold-invalid");
        }
        return new(true, null, costs.MaxLevel,
            levels.OrderBy(static row => row.FlowerId).ThenBy(static row => row.Level).ToArray(),
            new ReadOnlyDictionary<long, long>(gold));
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
