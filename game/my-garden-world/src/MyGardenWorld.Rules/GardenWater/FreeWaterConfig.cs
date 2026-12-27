using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Strict c_gameCfg projection for the free-water schedule and reward. Missing/bad fields fail closed.</summary>
public sealed record FreeWaterStaticConfig(
    bool Available,
    string? Error,
    IReadOnlyList<FreeWaterWindow> Windows,
    long RewardItemId,
    long RewardCount)
{
    public static FreeWaterStaticConfig Invalid(string error) =>
        new(false, error, Array.Empty<FreeWaterWindow>(), 0, 0);
}

public static class FreeWaterConfigReader
{
    public const string TableName = "c_gameCfg";
    public const long WaterItemId = 7;

    public static FreeWaterStaticConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null) return FreeWaterStaticConfig.Invalid("free-water-config-table-missing");
            var rows = GameDataTableDecoder.DecodeRows(table, TableName);
            return Create(rows);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return FreeWaterStaticConfig.Invalid("free-water-config-read-failed");
        }
    }

    public static FreeWaterStaticConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        JsonObject? meta = null;
        foreach (var row in rows)
        {
            if (row is null || row["id"] is not JsonValue idValue || !TryLong(idValue, out var id))
                return FreeWaterStaticConfig.Invalid("free-water-config-row-id-invalid");
            if (id != -1) continue;
            if (meta is not null) return FreeWaterStaticConfig.Invalid("free-water-config-meta-duplicate");
            meta = row;
        }
        if (meta is null) return FreeWaterStaticConfig.Invalid("free-water-config-meta-missing");

        if (meta["$freeWaterTime"] is not JsonArray { Count: > 0 } slots)
            return FreeWaterStaticConfig.Invalid("free-water-config-windows-invalid");
        var windows = new List<FreeWaterWindow>(slots.Count);
        foreach (var node in slots)
        {
            if (node is not JsonArray { Count: 2 } pair
                || pair[0] is not JsonValue startValue || !TryLong(startValue, out var start)
                || pair[1] is not JsonValue endValue || !TryLong(endValue, out var end)
                || start < 0 || end > 24 || start >= end || start > int.MaxValue || end > int.MaxValue)
                return FreeWaterStaticConfig.Invalid("free-water-config-windows-invalid");
            windows.Add(new FreeWaterWindow((int)start, (int)end));
        }
        for (var i = 0; i < windows.Count; i++)
            for (var j = i + 1; j < windows.Count; j++)
                if (windows[i].StartHour < windows[j].EndHour && windows[j].StartHour < windows[i].EndHour)
                    return FreeWaterStaticConfig.Invalid("free-water-config-windows-overlap");

        if (meta["$freeWaterNum"] is not JsonArray { Count: 2 } reward
            || reward[0] is not JsonValue itemValue || !TryLong(itemValue, out var itemId)
            || reward[1] is not JsonValue countValue || !TryLong(countValue, out var count)
            || itemId != WaterItemId || count <= 0)
            return FreeWaterStaticConfig.Invalid("free-water-config-reward-invalid");
        return new(true, null, windows.AsReadOnly(), itemId, count);
    }

    private static bool TryLong(JsonValue value, out long number)
    {
        number = 0;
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
