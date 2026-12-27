using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Strict read of only gold and requested elite item counts. Missing is unknown, never invented as zero.</summary>
public sealed record FlowerUpgradeInventoryReport(
    bool GoldKnown,
    long? Gold,
    string? GoldSourcePath,
    string? GoldError,
    bool BagKnown,
    string? BagSourcePath,
    string? BagError,
    IReadOnlyDictionary<long, long> ItemCounts,
    IReadOnlyList<long> UnresolvedItemIds,
    string? RequestError);

public static class FlowerUpgradeInventoryReader
{
    public const long GoldItemId = 11;

    public static FlowerUpgradeInventoryReport Read(JsonNode? syncValue, IEnumerable<long> eliteItemIds)
    {
        ArgumentNullException.ThrowIfNull(eliteItemIds);
        var requested = eliteItemIds.ToArray();
        if (requested.Any(static id => id <= 0)) return AllUnknown("flower-upgrade-item-id-invalid", requested);
        var ids = requested.Distinct().Order().ToArray();
        if (syncValue is not JsonObject root || root["$usrTot"] is not JsonObject usrTot)
            return AllUnknown("flower-upgrade-user-container-unavailable", ids);
        JsonObject user;
        string prefix;
        if (usrTot.TryGetPropertyValue("data", out var dataNode) && dataNode is not null)
        {
            if (dataNode is not JsonObject data) return AllUnknown("flower-upgrade-user-container-invalid", ids);
            user = data; prefix = "$usrTot.data";
        }
        else if (usrTot.TryGetPropertyValue("usr", out var usrNode) && usrNode is not null)
        {
            if (usrNode is not JsonObject usr) return AllUnknown("flower-upgrade-user-container-invalid", ids);
            user = usr; prefix = "$usrTot.usr";
        }
        else { user = usrTot; prefix = "$usrTot"; }

        JsonObject? bag = null; string? bagPath = null;
        foreach (var (parent, containerPath) in new[] { (user, prefix), (usrTot, "$usrTot") })
        {
            foreach (var name in new[] { "bag", "itemMap" })
            {
                if (!parent.TryGetPropertyValue(name, out var node) || node is null) continue;
                if (node is not JsonObject candidate)
                    return WithoutBag(user, prefix, ids, "flower-upgrade-bag-shape-invalid");
                bag = candidate; bagPath = containerPath + "." + name; break;
            }
            if (bag is not null) break;
        }
        var counts = new Dictionary<long, long>();
        var unresolved = new List<long>();
        if (bag is not null)
        {
            var lookupIds = ids.Contains(GoldItemId) ? ids : ids.Append(GoldItemId).Order().ToArray();
            foreach (var id in lookupIds)
            {
                if (bag.TryGetPropertyValue(id.ToString(CultureInfo.InvariantCulture), out var node) && TryCount(node, out var count))
                    counts[id] = count;
                else if (ids.Contains(id)) unresolved.Add(id);
            }
        }
        else unresolved.AddRange(ids);

        if (user.TryGetPropertyValue("gld", out var goldNode) && goldNode is not null)
        {
            if (!TryCount(goldNode, out var directGold))
                return new(false, null, null, "flower-upgrade-gold-invalid", bag is not null, bagPath, bag is null ? "flower-upgrade-bag-unavailable" : null,
                    new ReadOnlyDictionary<long, long>(counts), unresolved.AsReadOnly(), null);
            return new(true, directGold, prefix + ".gld", null, bag is not null, bagPath, bag is null ? "flower-upgrade-bag-unavailable" : null,
                new ReadOnlyDictionary<long, long>(counts), unresolved.AsReadOnly(), null);
        }
        if (bag is not null && counts.TryGetValue(GoldItemId, out var bagGold))
            return new(true, bagGold, bagPath + "[11]", null, true, bagPath, null,
                new ReadOnlyDictionary<long, long>(counts), unresolved.AsReadOnly(), null);
        return new(false, null, null, "flower-upgrade-gold-unresolved", bag is not null, bagPath,
            bag is null ? "flower-upgrade-bag-unavailable" : null, new ReadOnlyDictionary<long, long>(counts), unresolved.AsReadOnly(), null);
    }

    private static FlowerUpgradeInventoryReport WithoutBag(JsonObject user, string prefix, long[] ids, string error)
    {
        if (user.TryGetPropertyValue("gld", out var node) && node is not null && TryCount(node, out var gold))
            return new(true, gold, prefix + ".gld", null, false, null, error, new ReadOnlyDictionary<long, long>(new Dictionary<long, long>()), ids.AsReadOnly(), null);
        var goldError = user.ContainsKey("gld") && user["gld"] is not null ? "flower-upgrade-gold-invalid" : "flower-upgrade-gold-unresolved";
        return new(false, null, null, goldError, false, null, error, new ReadOnlyDictionary<long, long>(new Dictionary<long, long>()), ids.AsReadOnly(), null);
    }

    private static FlowerUpgradeInventoryReport AllUnknown(string error, long[] ids) =>
        new(false, null, null, error, false, null, error, new ReadOnlyDictionary<long, long>(new Dictionary<long, long>()),
            ids.AsReadOnly(), error);

    private static bool TryCount(JsonNode? node, out long count)
    {
        count = 0;
        if (node is not JsonValue value) return false;
        if (value.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || Math.Truncate(real) != real || real < 0 || real > long.MaxValue) return false;
            count = (long)real; return true;
        }
        if (value.TryGetValue<long>(out count) && count >= 0) return true;
        if (value.TryGetValue<int>(out var small) && small >= 0) { count = small; return true; }
        return false;
    }
}
