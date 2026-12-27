using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.BenefitBox;

/// <summary>c_benefitBox metadata projection. Missing/invalid fields use documented static fallbacks, not a write permit.</summary>
public sealed record BenefitBoxConfig(
    int BoxMax,
    int BoxCdSeconds,
    IReadOnlyList<double> RewardTypes,
    bool Available)
{
    public const int DefaultBoxMax = 8;
    public const int DefaultBoxCdSeconds = 3600;
    public const string TableName = "c_benefitBox";
    public static BenefitBoxConfig Defaults(bool available, IReadOnlyList<double>? rewards = null) =>
        new(DefaultBoxMax, DefaultBoxCdSeconds, rewards ?? [], available);
}

public static class BenefitBoxConfigReader
{
    public static BenefitBoxConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, BenefitBoxConfig.TableName);
            return table is null ? BenefitBoxConfig.Defaults(false) : Create(GameDataTableDecoder.DecodeRows(table, BenefitBoxConfig.TableName));
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return BenefitBoxConfig.Defaults(false);
        }
    }

    public static BenefitBoxConfig Create(IReadOnlyList<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var meta = rows.FirstOrDefault(static row => row is not null && (row.ContainsKey("$boxMax") || row["$rwdType"] is JsonArray));
        if (meta is null) return BenefitBoxConfig.Defaults(false);
        var max = ReadPositiveInt(meta["$boxMax"], BenefitBoxConfig.DefaultBoxMax);
        var cd = ReadPositiveInt(meta["$boxCd"], BenefitBoxConfig.DefaultBoxCdSeconds);
        var rewards = new List<double>();
        if (meta["$rwdType"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is JsonValue value && TryReal(value, out var number) && double.IsFinite(number))
                    rewards.Add(number);
            }
        }
        return new BenefitBoxConfig(max, cd, rewards.AsReadOnly(), true);
    }

    private static int ReadPositiveInt(JsonNode? node, int fallback)
    {
        if (node is not JsonValue value || !TryReal(value, out var raw) || !double.IsFinite(raw) || raw <= 0 || raw > int.MaxValue)
            return fallback;
        return Math.Max(1, (int)Math.Floor(raw));
    }

    private static bool TryReal(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number)) return true;
        if (value.TryGetValue<long>(out var integer)) { number = integer; return true; }
        if (value.TryGetValue<int>(out var small)) { number = small; return true; }
        number = 0;
        return false;
    }
}
