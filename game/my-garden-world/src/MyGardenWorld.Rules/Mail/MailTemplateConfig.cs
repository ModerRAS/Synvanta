using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;

namespace MyGardenWorld.Rules.Mail;

/// <summary>Read-only c_mail template projection. c_rwd attachment estimates are intentionally not parsed yet.</summary>
public sealed record MailTemplateConfig(
    bool Available,
    string? Error,
    int TemplateCount,
    IReadOnlyList<long> RefundTemplateIds,
    IReadOnlyDictionary<long, double> HoursByTemplate)
{
    public static MailTemplateConfig Empty(string error) =>
        new(false, error, 0, Array.Empty<long>(), new Dictionary<long, double>());
}

/// <summary>Strict reader for decoded c_mail rows: positive template id, finite positive hours, refund key flag.</summary>
public static class MailTemplateConfigReader
{
    public const string TableName = "c_mail";

    public static MailTemplateConfig Load(JsonNode? rawStaticConfig)
    {
        try
        {
            var table = GameDataTableDecoder.FindTable(rawStaticConfig, TableName);
            if (table is null)
            {
                return MailTemplateConfig.Empty("mail-config-table-missing");
            }

            return Create(GameDataTableDecoder.DecodeRows(table, TableName));
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentException)
        {
            return MailTemplateConfig.Empty("mail-config-read-failed");
        }
    }

    public static MailTemplateConfig Create(IReadOnlyList<JsonObject> rows)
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

        return count == 0
            ? MailTemplateConfig.Empty("mail-config-empty")
            : new MailTemplateConfig(true, null, count, refunds.Order().ToArray(),
                new SortedDictionary<long, double>(hours));
    }

    private static double ReadHoursOrZero(JsonObject row)
    {
        if (row["hours"] is not JsonValue value || !TryReal(value, out var hours) || !double.IsFinite(hours) || hours <= 0)
        {
            return 0;
        }

        return hours;
    }

    private static bool TryReal(JsonValue value, out double number)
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

    private static bool TryIntegral(JsonValue value, out long number)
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
