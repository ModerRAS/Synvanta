using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Strict local balance projection for the two currencies used by material shop. No account identity is retained.</summary>
public sealed record MaterialShopResourceBalances(
    bool GoldKnown,
    long? Gold,
    string? GoldSource,
    bool YuanbaoKnown,
    long? Yuanbao,
    string? YuanbaoSource,
    IReadOnlyList<string> Issues);

public static class MaterialShopResourceReader
{
    public const string GoldProperty = "gld";
    public const string YuanbaoProperty = "dmd";
    public const string GoldBagKey = "11";
    public const string YuanbaoBagKey = "1";

    public static MaterialShopResourceBalances Read(JsonNode? syncValue)
    {
        var issues = new List<string>();
        if (syncValue is not JsonObject root || root["$usrTot"] is not JsonObject usr || usr["data"] is not JsonObject data)
            return new(false, null, null, false, null, null, ["material-shop-user-data-missing"]);
        var (goldKnown, gold, goldSource) = ReadOne(data, GoldProperty, GoldBagKey, "gold", issues);
        var (yuanbaoKnown, yuanbao, yuanbaoSource) = ReadOne(data, YuanbaoProperty, YuanbaoBagKey, "yuanbao", issues);
        return new(goldKnown, gold, goldSource, yuanbaoKnown, yuanbao, yuanbaoSource, issues);
    }

    private static (bool Known, long? Value, string? Source) ReadOne(JsonObject data, string property, string bagKey, string resource, List<string> issues)
    {
        if (data.TryGetPropertyValue(property, out var prop) && prop is not null)
        {
            if (TryNonNegativeInteger(prop, out var explicitCount)) return (true, explicitCount, "$usrTot.data." + property);
            issues.Add("material-shop-" + resource + "-balance-invalid");
            return (false, null, null);
        }
        if (data["bag"] is JsonObject bag && bag.TryGetPropertyValue(bagKey, out var bagNode) && bagNode is not null)
        {
            if (TryNonNegativeInteger(bagNode, out var bagCount)) return (true, bagCount, "$usrTot.data.bag[" + bagKey + "]");
            issues.Add("material-shop-" + resource + "-bag-balance-invalid");
            return (false, null, null);
        }
        issues.Add("material-shop-" + resource + "-balance-unknown");
        return (false, null, null);
    }

    private static bool TryNonNegativeInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<string>(out var text))
        {
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || real < 0 || Math.Truncate(real) != real || real > long.MaxValue) return false;
            value = (long)real; return true;
        }
        if (json.TryGetValue<long>(out value)) return value >= 0;
        if (json.TryGetValue<int>(out var small)) { value = small; return small >= 0; }
        return false;
    }
}
