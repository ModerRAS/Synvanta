using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.Mail;

/// <summary>Read-only c_mail/c_rwd template projection. This is metadata only, never claim eligibility.</summary>
public sealed record MailTemplateConfig(
    bool Available,
    string? Error,
    int TemplateCount,
    IReadOnlyList<long> RefundTemplateIds,
    IReadOnlyDictionary<long, double> HoursByTemplate,
    IReadOnlyDictionary<long, IReadOnlyList<MailRewardItem>> TemplateItems)
{
    public static MailTemplateConfig Empty(string error) =>
        new(false, error, 0, Array.Empty<long>(), new Dictionary<long, double>(),
            new Dictionary<long, IReadOnlyList<MailRewardItem>>());
}

/// <summary>A decoded positive reward item/count pair; item id 2 is the experience estimate input.</summary>
public sealed record MailRewardItem(long ItemId, double Count);

/// <summary>Strict reader for decoded c_mail rows and optional c_rwd rows carrying a mail group id.</summary>
public static class MailTemplateConfigReader
{
    public const string TableName = "c_mail";
    public const string RewardTableName = "c_rwd";
    public const long ExperienceItemId = 2;

    public static MailTemplateConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null)
            {
                return MailTemplateConfig.Empty("mail-config-table-missing");
            }

            var mailRows = GameDataTableDecoder.DecodeRows(table, TableName);
            var rewardTable = GameDataTableDecoder.FindTable(rawStaticConfig, RewardTableName);
            var rewardRows = rewardTable is null
                ? Array.Empty<JsonObject>()
                : GameDataTableDecoder.DecodeRows(rewardTable, RewardTableName);
            return Create(mailRows, rewardRows);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return MailTemplateConfig.Empty("mail-config-read-failed");
        }
    }

    public static MailTemplateConfig Create(
        IReadOnlyList<JsonObject> rows,
        IReadOnlyList<JsonObject>? rewardRows = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var count = 0;
        var refunds = new List<long>();
        var hours = new Dictionary<long, double>();
        foreach (var row in rows)
        {
            if (row is null
                || row["id"] is not JsonValue idValue
                || !TryIntegral(idValue, out var id))
            {
                return MailTemplateConfig.Empty("mail-config-row-invalid");
            }

            if (id == -1)
            {
                continue;
            }

            if (id < 0 || !hours.TryAdd(id, ReadHoursOrZero(row)))
            {
                return MailTemplateConfig.Empty("mail-config-row-invalid");
            }

            count++;
            if (row["key"] is JsonValue keyValue
                && keyValue.TryGetValue<string>(out var key)
                && key.Contains("refund", StringComparison.OrdinalIgnoreCase))
            {
                refunds.Add(id);
            }
        }

        if (count == 0)
        {
            return MailTemplateConfig.Empty("mail-config-empty");
        }

        var templateItems = new Dictionary<long, List<MailRewardItem>>();
        foreach (var row in rewardRows ?? Array.Empty<JsonObject>())
        {
            if (row is null || !row.TryGetPropertyValue("mail", out var mailNode) || mailNode is null)
            {
                continue;
            }

            if (mailNode is not JsonValue mailValue
                || !TryIntegral(mailValue, out var groupId)
                || groupId <= 0
                || row["items"] is not JsonArray items)
            {
                return MailTemplateConfig.Empty("mail-reward-config-row-invalid");
            }

            if (!templateItems.TryGetValue(groupId, out var group))
            {
                group = [];
                templateItems.Add(groupId, group);
            }

            foreach (var itemNode in items)
            {
                if (itemNode is not JsonArray entry || entry.Count < 2
                    || entry[0] is not JsonValue itemIdValue || !TryIntegral(itemIdValue, out var itemId)
                    || itemId <= 0
                    || entry[1] is not JsonValue countValue || !TryReal(countValue, out var itemCount)
                    || !double.IsFinite(itemCount) || itemCount < 0)
                {
                    return MailTemplateConfig.Empty("mail-reward-config-item-invalid");
                }

                if (itemCount > 0)
                {
                    group.Add(new MailRewardItem(itemId, itemCount));
                }
            }
        }

        return new MailTemplateConfig(
            true,
            null,
            count,
            refunds.Order().ToArray(),
            new SortedDictionary<long, double>(hours),
            new SortedDictionary<long, IReadOnlyList<MailRewardItem>>(
                templateItems.ToDictionary(static pair => pair.Key,
                    static pair => (IReadOnlyList<MailRewardItem>)pair.Value.ToArray())));
    }

    private static double ReadHoursOrZero(JsonObject row)
    {
        if (row["hours"] is not JsonValue value || !TryReal(value, out var hours) || !double.IsFinite(hours) || hours <= 0)
        {
            return 0;
        }

        return hours;
    }

    internal static bool TryReal(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number))
        {
            return true;
        }

        if (value.TryGetValue<long>(out var integer)) { number = integer; return true; }
        if (value.TryGetValue<int>(out var small)) { number = small; return true; }
        number = 0;
        return false;
    }

    internal static bool TryIntegral(JsonValue value, out long number)
    {
        if (value.TryGetValue<long>(out number)) return true;
        if (value.TryGetValue<int>(out var small)) { number = small; return true; }
        number = 0;
        if (!value.TryGetValue<double>(out var real) || !double.IsFinite(real) || Math.Truncate(real) != real
            || real < long.MinValue || real > long.MaxValue)
        {
            return false;
        }
        number = (long)real;
        return true;
    }
}
