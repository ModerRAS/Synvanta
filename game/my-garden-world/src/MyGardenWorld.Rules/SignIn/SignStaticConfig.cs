using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.SignIn;

/// <summary>A normalized config reward pair. The server, not config, remains the authority on granted items.</summary>
public sealed record SignReward(long ItemId, long Count);

/// <summary>Read-only daily sign tier from c_sign. It is data, not an authorization to write.</summary>
public sealed record SignDailyTier(int Day, IReadOnlyList<SignReward> Rewards)
{
    public SignReward? PrimaryReward => Rewards.Count > 0 ? Rewards[0] : null;
}

/// <summary>Read-only cumulative tier from c_sign metadata; GradeIndex is the original array index.</summary>
public sealed record SignGradeTier(int GradeIndex, int ThresholdDay, IReadOnlyList<SignReward> Rewards)
{
    public SignReward? PrimaryReward => Rewards.Count > 0 ? Rewards[0] : null;
}

/// <summary>
/// Parsed read-only view of the official c_sign static table. Channel/first-sign, seven-day activity,
/// and paid patch actions are intentionally not promoted to commands here. The planner config is null
/// when the table is unavailable, and an intentionally invalid SignConfig when metadata is malformed.
/// </summary>
public sealed record SignStaticConfig(
    bool Available,
    IReadOnlyList<SignDailyTier> DailyTiers,
    IReadOnlyList<SignGradeTier> GradeTiers,
    bool GradeConfigValid,
    int? CircleDays,
    int? NewEndDay,
    int? CircleEndDay,
    int PatchCostItemId,
    bool PatchEnables)
{
    public static SignStaticConfig Empty { get; } = new(
        false,
        Array.Empty<SignDailyTier>(),
        Array.Empty<SignGradeTier>(),
        false,
        null,
        null,
        null,
        SignStaticConfigReader.SignPatchCostItemId,
        false);

    /// <summary>
    /// Planner input. Null means config missing; a non-null invalid SignConfig means metadata exists but
    /// cannot be trusted, so the planner fails closed without rewriting malformed arrays into usable ones.
    /// </summary>
    public SignConfig? ToPlannerConfig()
    {
        if (!Available)
        {
            return null;
        }

        return GradeConfigValid
            ? new SignConfig(GradeTiers.Select(tier => tier.ThresholdDay).ToArray())
            : new SignConfig(Array.Empty<int>());
    }
}

/// <summary>Pure C# parser for c_sign rows decoded by <see cref="GameDataTableDecoder"/>.</summary>
public static class SignStaticConfigReader
{
    public const string SignTable = "c_sign";
    public const int SignPatchCostItemId = 1;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static SignStaticConfig Read(JsonNode? rawConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawConfig, SignTable);
            if (table is null)
            {
                return SignStaticConfig.Empty;
            }

            var rows = GameDataTableDecoder.DecodeRows(table, SignTable);
            if (rows.Count == 0)
            {
                return SignStaticConfig.Empty;
            }

            var dailyTiers = new List<SignDailyTier>();
            JsonObject? meta = null;
            foreach (var row in rows)
            {
                var id = ReadNumber(row["id"]);
                if (id is null)
                {
                    continue;
                }

                if (id < 0)
                {
                    meta = row;
                    continue;
                }

                if (!TryToInt32(id.Value, out var day))
                {
                    continue;
                }

                var rewards = NormalizeRewards(row["rewards"]);
                if (rewards.Count > 0)
                {
                    dailyTiers.Add(new SignDailyTier(day, rewards));
                }
            }

            dailyTiers.Sort(static (left, right) => left.Day.CompareTo(right.Day));
            var (gradeTiers, gradeConfigValid) = ReadGradeTiers(meta);

            return new SignStaticConfig(
                true,
                dailyTiers,
                gradeTiers,
                gradeConfigValid,
                ReadMetaInt(meta, "$circleDays"),
                ReadMetaInt(meta, "$newEndDay"),
                ReadMetaInt(meta, "$circleEndDay"),
                SignPatchCostItemId,
                false);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return SignStaticConfig.Empty;
        }
    }

    private static (IReadOnlyList<SignGradeTier> Tiers, bool Valid) ReadGradeTiers(JsonObject? meta)
    {
        if (meta?["$grade"] is not JsonArray gradeDays || gradeDays.Count == 0)
        {
            return (Array.Empty<SignGradeTier>(), false);
        }

        var gradeRewards = meta["$gradeReward"] as JsonArray;
        var tiers = new List<SignGradeTier>();
        var valid = true;
        var previous = 0;
        for (var index = 0; index < gradeDays.Count; index++)
        {
            var dayNumber = ReadNumber(gradeDays[index]);
            if (dayNumber is null || !TryToInt32(dayNumber.Value, out var day))
            {
                valid = false;
                continue;
            }

            if (day <= previous)
            {
                valid = false;
            }

            previous = day;
            var rewards = gradeRewards is not null && index < gradeRewards.Count
                ? NormalizeRewards(gradeRewards[index])
                : Array.Empty<SignReward>();
            tiers.Add(new SignGradeTier(index, day, rewards));
        }

        if (tiers.Count != gradeDays.Count || tiers.Count == 0)
        {
            valid = false;
        }

        return (tiers, valid);
    }

    private static IReadOnlyList<SignReward> NormalizeRewards(JsonNode? rewards)
    {
        if (rewards is not JsonArray array || array.Count == 0)
        {
            return Array.Empty<SignReward>();
        }

        var rows = array[0] is JsonArray ? array : new JsonArray(rewards.DeepClone());
        var items = new List<SignReward>();
        foreach (var rowNode in rows)
        {
            if (rowNode is not JsonArray row || row.Count < 2)
            {
                continue;
            }

            var itemIdNumber = ReadNumber(row[0]);
            var countNumber = ReadNumber(row[1]);
            if (itemIdNumber is null || countNumber is null
                || !TryToInt64(itemIdNumber.Value, out var itemId)
                || !TryToInt64(countNumber.Value, out var count))
            {
                continue;
            }

            items.Add(new SignReward(itemId, count));
        }

        return items;
    }

    private static int? ReadMetaInt(JsonObject? meta, string property)
    {
        var number = meta is null ? null : ReadNumber(meta[property]);
        return number is not null && TryToInt32(number.Value, out var value) ? value : null;
    }

    private static double? ReadNumber(JsonNode? node)
    {
        if (node is not JsonValue)
        {
            return null;
        }

        if (node.GetValueKind() == JsonValueKind.Number)
        {
            return double.TryParse(node.ToJsonString(), NumberStyles.Float, Invariant, out var numeric) && double.IsFinite(numeric)
                ? numeric
                : null;
        }

        if (node.GetValueKind() == JsonValueKind.String && node.GetValue<string>() is { } text)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            return double.TryParse(trimmed, NumberStyles.Float, Invariant, out var numeric) && double.IsFinite(numeric)
                ? numeric
                : null;
        }

        return null;
    }

    private static bool TryToInt32(double number, out int value)
    {
        value = 0;
        if (number != Math.Truncate(number) || number < int.MinValue || number > int.MaxValue)
        {
            return false;
        }

        value = (int)number;
        return true;
    }

    private static bool TryToInt64(double number, out long value)
    {
        value = 0;
        if (number != Math.Truncate(number) || number < long.MinValue || number > long.MaxValue)
        {
            return false;
        }

        value = (long)number;
        return true;
    }
}
