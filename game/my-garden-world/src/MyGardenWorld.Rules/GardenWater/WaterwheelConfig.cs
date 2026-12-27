using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>One explicit bucket water reward amount and its configured weight.</summary>
public sealed record WaterwheelRewardBand(long Amount, long Weight);

/// <summary>Strict c_waterwheel projection; probability selection and reward credit remain unimplemented.</summary>
public sealed record WaterwheelStaticConfig(
    bool Available,
    string? Error,
    long BucketCreateSeconds,
    long BucketExistMax,
    long BucketGetMax,
    IReadOnlyList<WaterwheelRewardBand> WaterRewards)
{
    public static WaterwheelStaticConfig Invalid(string error) => new(false, error, 0, 0, 0, Array.Empty<WaterwheelRewardBand>());
    public long BucketCreateMilliseconds => checked(BucketCreateSeconds * 1000);
    public long MinimumWaterReward => Available ? WaterRewards.Min(static band => band.Amount) : 0;
    public long MaximumWaterReward => Available ? WaterRewards.Max(static band => band.Amount) : 0;
    public long TotalRewardWeight => Available ? WaterRewards.Aggregate(0L, static (sum, band) => checked(sum + band.Weight)) : 0;
}

public static class WaterwheelConfigReader
{
    public const string TableName = "c_waterwheel";
    public const long WaterItemId = 7;

    public static WaterwheelStaticConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null) return WaterwheelStaticConfig.Invalid("waterwheel-config-table-missing");
            return Create(GameDataTableDecoder.DecodeRows(table, TableName));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return WaterwheelStaticConfig.Invalid("waterwheel-config-read-failed");
        }
    }

    public static WaterwheelStaticConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        JsonObject? meta = null;
        foreach (var row in rows)
        {
            if (row is null || row["id"] is not JsonValue idValue || !TryLong(idValue, out var id))
                return WaterwheelStaticConfig.Invalid("waterwheel-config-row-id-invalid");
            if (id != -1) continue;
            if (meta is not null) return WaterwheelStaticConfig.Invalid("waterwheel-config-meta-duplicate");
            meta = row;
        }
        if (meta is null) return WaterwheelStaticConfig.Invalid("waterwheel-config-meta-missing");

        if (!TryPositive(meta["$bucketCreateCd"], out var createSeconds)
            || !TryPositive(meta["$bucketExistMax"], out var existMax)
            || !TryPositive(meta["$bucketGetMax"], out var getMax)
            || createSeconds > long.MaxValue / 1000)
            return WaterwheelStaticConfig.Invalid("waterwheel-config-limits-invalid");
        if (meta["$bucketWaterNum"] is not JsonArray { Count: > 0 } rewards)
            return WaterwheelStaticConfig.Invalid("waterwheel-config-rewards-invalid");
        var bands = new List<WaterwheelRewardBand>(rewards.Count);
        long totalWeight = 0;
        foreach (var node in rewards)
        {
            if (node is not JsonArray { Count: 3 } triple
                || !TryLong(triple[0], out var itemId) || itemId != WaterItemId
                || !TryLong(triple[1], out var amount) || amount <= 0
                || !TryLong(triple[2], out var weight) || weight <= 0
                || bands.Any(band => band.Amount == amount))
                return WaterwheelStaticConfig.Invalid("waterwheel-config-rewards-invalid");
            try { totalWeight = checked(totalWeight + weight); }
            catch (OverflowException) { return WaterwheelStaticConfig.Invalid("waterwheel-config-rewards-invalid"); }
            bands.Add(new WaterwheelRewardBand(amount, weight));
        }
        return new(true, null, createSeconds, existMax, getMax, bands.AsReadOnly());
    }

    private static bool TryPositive(JsonNode? node, out long number)
    {
        number = 0;
        return node is JsonValue value && TryLong(value, out number) && number > 0;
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
