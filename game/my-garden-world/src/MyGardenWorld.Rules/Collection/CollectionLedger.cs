using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Collection;

/// <summary>One trusted rwdMap entry. RecvIds are canonical positive integers and sorted by the reader.</summary>
public sealed record CollectionLedgerEntry(long Type, double Exp, IReadOnlyList<long> RecvIds);

/// <summary>All three supported lines known together; otherwise no line may be planned.</summary>
public sealed record CollectionLedgerReadResult(bool Known, string? Error, IReadOnlyList<CollectionLedgerEntry> Entries)
{
    public static CollectionLedgerReadResult Unknown(string error) =>
        new(false, error, Array.Empty<CollectionLedgerEntry>());

    public CollectionLedgerEntry? Find(long type) => Entries.FirstOrDefault(entry => entry.Type == type);
}

/// <summary>Strict reader for collectRwdTot.rwdMap / $collectRwdTot.rwdMap. Bare rwdMap is never trusted.</summary>
public static class CollectionLedgerReader
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static CollectionLedgerReadResult ReadAll(JsonNode? syncValue)
    {
        if (!TryGetMap(syncValue, out var map, out var error))
        {
            return CollectionLedgerReadResult.Unknown(error!);
        }

        var entries = new List<CollectionLedgerEntry>();
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            if (!TryReadEntryFromMap(map, type, out var entry, out error))
            {
                return CollectionLedgerReadResult.Unknown(error!);
            }

            entries.Add(entry);
        }

        return new CollectionLedgerReadResult(true, null, entries);
    }

    public static bool TryReadEntry(JsonNode? syncValue, long type, out CollectionLedgerEntry entry, out string? error)
    {
        entry = null!;
        if (!CollectionStaticConfig.SupportedTypes.Contains(type))
        {
            error = "collection-type-unsupported";
            return false;
        }

        return TryGetMap(syncValue, out var map, out error) && TryReadEntryFromMap(map, type, out entry, out error);
    }

    private static bool TryGetMap(JsonNode? syncValue, out JsonObject map, out string? error)
    {
        map = null!;
        error = null;
        if (syncValue is not JsonObject root)
        {
            error = "collection-ledger-root-invalid";
            return false;
        }

        var primaryPresent = TryAtPath(root, "collectRwdTot", out var primary);
        var aliasPresent = TryAtPath(root, "$collectRwdTot", out var alias);
        if (primaryPresent && aliasPresent)
        {
            if (!JsonNode.DeepEquals(primary, alias))
            {
                error = "collection-ledger-roots-conflict";
                return false;
            }
        }
        else if (!primaryPresent && !aliasPresent)
        {
            error = "collection-ledger-unknown";
            return false;
        }

        var candidate = primaryPresent ? primary : alias;
        if (candidate is not JsonObject value)
        {
            error = "collection-ledger-map-invalid";
            return false;
        }

        map = value;
        return true;
    }

    private static bool TryAtPath(JsonObject root, string containerName, out JsonNode? map)
    {
        map = null;
        return root[containerName] is JsonObject container
            && container.TryGetPropertyValue("rwdMap", out map);
    }

    private static bool TryReadEntryFromMap(JsonObject map, long type, out CollectionLedgerEntry entry, out string? error)
    {
        entry = null!;
        error = null;
        var key = type.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!map.TryGetPropertyValue(key, out var node))
        {
            error = $"collection-ledger-type-missing:{key}";
            return false;
        }

        if (node is not JsonObject value
            || value["exp"] is not JsonValue expValue
            || !CollectionJsonNumbers.TryReal(expValue, out var exp)
            || !double.IsFinite(exp) || exp < 0 || exp > MaxSafeInteger)
        {
            error = $"collection-ledger-entry-invalid:{key}";
            return false;
        }

        if (value["recvIds"] is not JsonArray recvIds)
        {
            error = $"collection-ledger-recv-ids-invalid:{key}";
            return false;
        }

        var ids = new HashSet<long>();
        foreach (var item in recvIds)
        {
            if (item is not JsonValue itemValue
                || !CollectionJsonNumbers.TryIntegral(itemValue, out var id)
                || id <= 0
                || id > MaxSafeInteger
                || !ids.Add(id))
            {
                error = $"collection-ledger-recv-ids-invalid:{key}";
                return false;
            }
        }

        entry = new CollectionLedgerEntry(type, exp, ids.Order().ToArray());
        return true;
    }
}
