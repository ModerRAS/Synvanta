using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.Collection;

/// <summary>One configured collection threshold. Rewards are intentionally not consumed by decision rules.</summary>
public sealed record CollectionTier(long Id, long Type, long Lvl, double Exp);

/// <summary>One supported collection line in lvl/id order.</summary>
public sealed record CollectionTierSeries(long Type, IReadOnlyList<CollectionTier> Tiers);

/// <summary>Strict c_flowerCollect projection. Any malformed row invalidates the whole table.</summary>
public sealed record CollectionStaticConfig(
    bool Available,
    string? Error,
    IReadOnlyList<CollectionTierSeries> Series,
    IReadOnlyList<long> OtherTypes)
{
    public static readonly IReadOnlyList<long> SupportedTypes = [11, 12, 13];

    public static CollectionStaticConfig Empty(string error) =>
        new(false, error, Array.Empty<CollectionTierSeries>(), Array.Empty<long>());

    public CollectionTierSeries? FindSeries(long type) =>
        Series.FirstOrDefault(series => series.Type == type);
}

/// <summary>Pure parser for decoded c_flowerCollect rows; no file or network access.</summary>
public static class CollectionStaticConfigReader
{
    public const string TableName = "c_flowerCollect";
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static CollectionStaticConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null)
            {
                return CollectionStaticConfig.Empty("config-table-missing");
            }

            var rows = GameDataTableDecoder.DecodeRows(table, TableName);
            return Create(rows);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return CollectionStaticConfig.Empty("config-read-failed");
        }
    }

    public static CollectionStaticConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var byType = new Dictionary<long, List<CollectionTier>>();
        var ids = new HashSet<(long Type, long Id)>();
        foreach (var row in rows)
        {
            if (row is not null && IsMetaRow(row))
            {
                continue;
            }

            if (row is null
                || !TryInteger(row, "type", out var type) || type <= 0
                || !TryInteger(row, "id", out var id) || id <= 0
                || !TryInteger(row, "lvl", out var lvl) || lvl < 0
                || !TryExp(row, out var exp))
            {
                return CollectionStaticConfig.Empty("config-row-invalid");
            }

            if (!ids.Add((type, id)))
            {
                return CollectionStaticConfig.Empty("config-tier-duplicate");
            }

            if (!byType.TryGetValue(type, out var tiers))
            {
                tiers = [];
                byType.Add(type, tiers);
            }

            tiers.Add(new CollectionTier(id, type, lvl, exp));
        }

        var series = new List<CollectionTierSeries>();
        var otherTypes = new List<long>();
        foreach (var pair in byType.OrderBy(static pair => pair.Key))
        {
            if (!CollectionStaticConfig.SupportedTypes.Contains(pair.Key))
            {
                otherTypes.Add(pair.Key);
                continue;
            }

            series.Add(new CollectionTierSeries(pair.Key, pair.Value.OrderBy(static tier => tier.Lvl).ThenBy(static tier => tier.Id).ToArray()));
        }

        return series.Count == 0
            ? CollectionStaticConfig.Empty("flower-collect-tiers-missing")
            : new CollectionStaticConfig(true, null, series, otherTypes);
    }

    private static bool TryInteger(JsonObject row, string name, out long value)
    {
        value = 0;
        return row[name] is JsonValue jsonValue
            && CollectionJsonNumbers.TryIntegral(jsonValue, out value)
            && value >= 0 && value <= MaxSafeInteger;
    }

    private static bool IsMetaRow(JsonObject row)
    {
        return row.Count == 1
            && row["id"] is JsonValue idValue
            && CollectionJsonNumbers.TryIntegral(idValue, out var id)
            && id == -1;
    }

    private static bool TryExp(JsonObject row, out double exp)
    {
        exp = 0;
        if (row["exp"] is not JsonValue value || !CollectionJsonNumbers.TryReal(value, out exp))
        {
            return false;
        }

        return double.IsFinite(exp) && exp >= 0 && exp <= MaxSafeInteger;
    }
}

/// <summary>Reads a JsonValue as a safe integer whether the table decoder left it double- or long-backed.</summary>
internal static class CollectionJsonNumbers
{
    public static bool TryReal(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number))
        {
            return true;
        }

        number = 0;
        if (value.TryGetValue<long>(out var integer))
        {
            number = integer;
            return true;
        }

        if (value.TryGetValue<int>(out var small))
        {
            number = small;
            return true;
        }

        return false;
    }

    public static bool TryIntegral(JsonValue value, out long number)
    {
        if (value.TryGetValue<long>(out number))
        {
            return true;
        }

        number = 0;
        if (value.TryGetValue<int>(out var small))
        {
            number = small;
            return true;
        }

        if (!value.TryGetValue<double>(out var real)
            || !double.IsFinite(real)
            || Math.Truncate(real) != real
            || real < long.MinValue
            || real > long.MaxValue)
        {
            return false;
        }

        number = (long)real;
        return true;
    }
}
