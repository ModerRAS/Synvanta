using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Strict static c_shop_cultivate projection. Missing/invalid values never become invented limits or quotas.</summary>
public sealed record MaterialShopItemConfig(
    long ShopId,
    long RewardItemId,
    long RewardCount,
    long PriceItemId,
    long BasePriceNum,
    long LimitNum,
    long UnlockLevel,
    long Sort);

public sealed record MaterialShopStaticConfig(
    bool Available,
    string? Error,
    int? FreeRefreshTimes,
    long AutoRefreshSeconds,
    IReadOnlyList<MaterialShopItemConfig> Rows)
{
    public static MaterialShopStaticConfig Invalid(string error) =>
        new(false, error, null, 0, Array.Empty<MaterialShopItemConfig>());
}

public static class MaterialShopConfigReader
{
    public const string TableName = "c_shop_cultivate";

    public static MaterialShopStaticConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null) return MaterialShopStaticConfig.Invalid("material-shop-config-table-missing");
            var rows = GameDataTableDecoder.DecodeRows(table, TableName);
            return Create(rows);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return MaterialShopStaticConfig.Invalid("material-shop-config-read-failed");
        }
    }

    public static MaterialShopStaticConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        JsonObject? meta = null;
        var items = new List<MaterialShopItemConfig>();
        var ids = new HashSet<long>();
        foreach (var row in rows)
        {
            if (row is null || row["id"] is not JsonValue idValue || !TryLong(idValue, out var id))
                return MaterialShopStaticConfig.Invalid("material-shop-config-row-id-invalid");
            if (id == -1) { if (meta is not null) return MaterialShopStaticConfig.Invalid("material-shop-config-meta-duplicate"); meta = row; continue; }
            if (id <= 0 || !ids.Add(id)) return MaterialShopStaticConfig.Invalid("material-shop-config-row-id-invalid");
            if (!TryFirstPair(row["items"], out var rewardItemId, out var rewardCount) || rewardItemId <= 0 || rewardCount <= 0
                || !TryPair(row["costs"], out var priceItemId, out var basePrice) || priceItemId <= 0 || basePrice <= 0
                || row["bLimit"] is not JsonArray { Count: > 0 } limitArray || !TryNonNegativeLimit(limitArray[0], out var limit)
                || !TryOptionalNonNegativeLong(row, "unlock_lvl", out var unlock, out var hasUnlock)
                || !TryOptionalNonNegativeLong(row, "sort", out var sort, out var hasSort))
                return MaterialShopStaticConfig.Invalid("material-shop-config-item-invalid");
            items.Add(new( id, rewardItemId, rewardCount, priceItemId, basePrice, limit,
                hasUnlock ? unlock : 0, hasSort ? sort : 0));
        }
        if (meta is null) return MaterialShopStaticConfig.Invalid("material-shop-config-meta-missing");
        if (!TryNonNegativeLong(meta["$frTimes"], out var free) || free > int.MaxValue
            || !TryNonNegativeLong(meta["$autoRefreshCd"], out var autoRefresh))
            return MaterialShopStaticConfig.Invalid("material-shop-config-meta-invalid");
        return new(true, null, (int)free, autoRefresh, items.OrderBy(static item => item.Sort).ThenBy(static item => item.ShopId).ToArray());
    }

    private static bool TryFirstPair(JsonNode? node, out long first, out long second)
    {
        first = second = 0;
        return node is JsonArray { Count: > 0 } outer && outer[0] is JsonArray inner && TryPair(inner, out first, out second);
    }

    private static bool TryPair(JsonNode? node, out long first, out long second)
    {
        first = second = 0;
        return node is JsonArray { Count: >= 2 } array && array[0] is JsonValue a && TryLong(a, out first)
            && array[1] is JsonValue b && TryLong(b, out second);
    }

    private static bool TryNonNegativeLimit(JsonNode? node, out long value)
    {
        value = 0;
        if (node is JsonValue json && json.TryGetValue<string>(out var text)
            && long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        { if (parsed < 0) return false; value = parsed; return true; }
        return node is JsonValue number && TryLong(number, out value) && value >= 0;
    }

    private static bool TryOptionalNonNegativeLong(JsonObject row, string name, out long value, out bool present)
    {
        value = 0; present = row.TryGetPropertyValue(name, out var node) && node is not null;
        return !present || (node is JsonValue json && TryLong(json, out value) && value >= 0);
    }

    private static bool TryNonNegativeLong(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue json && TryLong(json, out value) && value >= 0;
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
