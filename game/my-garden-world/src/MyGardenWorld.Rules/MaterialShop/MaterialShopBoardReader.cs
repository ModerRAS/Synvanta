using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Strict projection of canonical shopCultivate dynamic board; malformed individual rows are skipped with reasons.</summary>
public sealed record MaterialShopBoardReport(
    bool LedgerKnown,
    string? Error,
    long? MrCount,
    IReadOnlyList<MaterialShopPurchaseRow> Rows,
    IReadOnlyList<string> Issues);

public static class MaterialShopBoardReader
{
    public static MaterialShopBoardReport Read(JsonNode? syncValue, MaterialShopStaticConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.Available) return Invalid("material-shop-ledger-config-unavailable");
        if (syncValue is not JsonObject root || root["shopCultivate"] is not JsonObject shop)
            return Invalid("material-shop-ledger-missing");
        if (shop["infoMap"] is not JsonObject infoMap) return Invalid("material-shop-info-map-invalid");
        if (shop["bRecord"] is not JsonObject recordMap) return Invalid("material-shop-bought-record-invalid");
        long? mrCount = null;
        var issues = new List<string>();
        if (shop.TryGetPropertyValue("mrCount", out var mrNode) && mrNode is not null)
        {
            if (TryIntegral(mrNode, out var mr) && mr >= 0) mrCount = mr;
            else issues.Add("material-shop-mr-count-invalid");
        }
        var configById = config.Rows.ToDictionary(static row => row.ShopId);
        var rows = new List<MaterialShopPurchaseRow>();
        foreach (var pair in infoMap)
        {
            if (!long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var shopId) || shopId <= 0)
            { issues.Add("material-shop-board-row-id-invalid"); continue; }
            if (!configById.TryGetValue(shopId, out var configured))
            { issues.Add("material-shop-board-row-config-missing:" + shopId.ToString(CultureInfo.InvariantCulture)); continue; }
            var costs = NormalizeCosts(pair.Value);
            if (costs is not { Count: >= 2 } || !TryIntegral(costs[0], out var priceItemId) || priceItemId <= 0
                || !TryIntegral(costs[1], out var priceNum))
            { issues.Add("material-shop-board-row-cost-invalid:" + shopId.ToString(CultureInfo.InvariantCulture)); continue; }
            long bought = 0;
            if (recordMap.TryGetPropertyValue(shopId.ToString(CultureInfo.InvariantCulture), out var boughtNode) && boughtNode is not null)
            {
                if (!TryIntegral(boughtNode, out bought) || bought < 0)
                { issues.Add("material-shop-board-row-bought-invalid:" + shopId.ToString(CultureInfo.InvariantCulture)); continue; }
            }
            var remaining = bought >= configured.LimitNum ? 0 : configured.LimitNum - bought;
            var canBuy = remaining > 0 && priceItemId == MaterialShopPurchasePlanner.GoldItemId && priceNum > 0;
            rows.Add(new MaterialShopPurchaseRow(shopId, canBuy, priceItemId, priceNum));
        }
        return new(true, null, mrCount, rows, issues);
    }

    private static JsonArray? NormalizeCosts(JsonNode? node)
    {
        if (node is not JsonArray outer) return null;
        return outer.Count > 0 && outer[0] is JsonArray nested ? nested : outer;
    }

    private static bool TryIntegral(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || Math.Truncate(real) != real || real < long.MinValue || real > long.MaxValue) return false;
            value = (long)real; return true;
        }
        if (json.TryGetValue<long>(out value)) return true;
        if (json.TryGetValue<int>(out var small)) { value = small; return true; }
        return false;
    }

    private static MaterialShopBoardReport Invalid(string error) => new(false, error, null, [], []);
}
