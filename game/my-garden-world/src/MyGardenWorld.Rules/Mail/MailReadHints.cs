using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Mail;

/// <summary>Expiry inferred from local evidence. Unknown/invalid evidence never falls through to a guessed timestamp.</summary>
public sealed record MailExpiryResolution(long? ExpiresAtUnixMs, string Source, string? Issue)
{
    public bool Resolved => ExpiresAtUnixMs.HasValue;
}

public static class MailExpiryResolver
{
    public const long HourMilliseconds = 60L * 60 * 1000;
    public const string ServerTimeSource = "server-eTime";
    public const string ReadDeleteSource = "read-delete";
    public const string TemplateHoursSource = "template-hours";
    public const string UnknownSource = "unknown";

    /// <summary>Precedence: valid server eTime, read-at + readDelHours, then cTime + c_mail.hours.</summary>
    public static MailExpiryResolution Resolve(JsonObject mail, MailTemplateConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (mail.TryGetPropertyValue("eTime", out var eTime) && eTime is not null)
        {
            return TryParseTime(eTime, out var serverExpiry)
                ? new MailExpiryResolution(serverExpiry, ServerTimeSource, null)
                : new MailExpiryResolution(null, UnknownSource, "mail-expiry-server-time-invalid");
        }

        if (mail["isRead"] is JsonValue isReadValue && isReadValue.TryGetValue<bool>(out var isRead) && isRead
            && mail.TryGetPropertyValue("rTime", out var rTime) && rTime is not null
            && TryParseTime(rTime, out var readAt)
            && mail["readDelHours"] is JsonValue readHoursValue
            && MailTemplateConfigReader.TryReal(readHoursValue, out var readHours)
            && double.IsFinite(readHours) && readHours > 0)
        {
            return AddHours(readAt, readHours, ReadDeleteSource);
        }

        if (config is { Available: true }
            && mail["tmpId"] is JsonValue templateValue
            && MailTemplateConfigReader.TryIntegral(templateValue, out var templateId)
            && config.HoursByTemplate.TryGetValue(templateId, out var templateHours)
            && templateHours > 0
            && mail.TryGetPropertyValue("cTime", out var cTime) && cTime is not null
            && TryParseTime(cTime, out var createdAt))
        {
            return AddHours(createdAt, templateHours, TemplateHoursSource);
        }

        return new MailExpiryResolution(null, UnknownSource, "mail-expiry-unknown");
    }

    private static MailExpiryResolution AddHours(long timestampMs, double hours, string source)
    {
        var delta = hours * HourMilliseconds;
        if (!double.IsFinite(delta) || delta > long.MaxValue - timestampMs || delta < long.MinValue + timestampMs)
        {
            return new MailExpiryResolution(null, UnknownSource, "mail-expiry-overflow");
        }

        var expiry = timestampMs + (long)Math.Round(delta, MidpointRounding.AwayFromZero);
        return expiry > 0
            ? new MailExpiryResolution(expiry, source, null)
            : new MailExpiryResolution(null, UnknownSource, "mail-expiry-overflow");
    }

    public static bool TryParseTime(JsonNode? node, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<double>(out var numeric))
        {
            return FromNumeric(numeric, out unixMilliseconds);
        }

        if (value.TryGetValue<long>(out var integer))
        {
            return FromNumeric(integer, out unixMilliseconds);
        }

        if (value.TryGetValue<int>(out var small))
        {
            return FromNumeric(small, out unixMilliseconds);
        }

        if (value.TryGetValue<string>(out var text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            unixMilliseconds = parsed.ToUnixTimeMilliseconds();
            return unixMilliseconds > 0;
        }

        return false;
    }

    private static bool FromNumeric(double value, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        if (!double.IsFinite(value) || value <= 0)
        {
            return false;
        }

        var normalized = value < 1_000_000_000_000d ? value * 1000d : value;
        if (!double.IsFinite(normalized) || normalized > long.MaxValue)
        {
            return false;
        }

        var rounded = (long)Math.Round(normalized, MidpointRounding.AwayFromZero);
        if (rounded <= 0)
        {
            return false;
        }

        unixMilliseconds = rounded;
        return true;
    }
}

/// <summary>Read-only item-id-2 sum; not a server experience guarantee and never a claim permit.</summary>
public sealed record MailExperienceEstimate(double EstimatedExperience, string Source);

public static class MailExperienceEstimator
{
    public const string MailItemsSource = "mail-items";
    public const string TemplateGroupsSource = "c_rwd-mail-group";
    public const string NoneSource = "none";

    public static MailExperienceEstimate Estimate(JsonObject mail, MailTemplateConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(mail);
        var serverExperience = SumExperience(mail["items"] as JsonArray);
        if (serverExperience > 0)
        {
            return new MailExperienceEstimate(serverExperience, MailItemsSource);
        }

        if (config is { Available: true }
            && mail["tmpId"] is JsonValue templateValue
            && MailTemplateConfigReader.TryIntegral(templateValue, out var templateId)
            && config.TemplateItems.TryGetValue(templateId, out var groups))
        {
            var templateExperience = 0d;
            foreach (var group in groups)
            {
                if (group.ItemId == MailTemplateConfigReader.ExperienceItemId)
                {
                    templateExperience += group.Count;
                }
            }

            if (double.IsFinite(templateExperience) && templateExperience > 0)
            {
                return new MailExperienceEstimate(templateExperience, TemplateGroupsSource);
            }
        }

        return new MailExperienceEstimate(0, NoneSource);
    }

    private static double SumExperience(JsonArray? items)
    {
        if (items is null)
        {
            return 0;
        }

        var total = 0d;
        foreach (var itemNode in items)
        {
            if (itemNode is not JsonArray entry || entry.Count < 2
                || entry[0] is not JsonValue itemIdValue
                || !MailTemplateConfigReader.TryIntegral(itemIdValue, out var itemId)
                || itemId != MailTemplateConfigReader.ExperienceItemId
                || entry[1] is not JsonValue countValue
                || !MailTemplateConfigReader.TryReal(countValue, out var count)
                || !double.IsFinite(count) || count <= 0)
            {
                continue;
            }

            total += count;
            if (!double.IsFinite(total))
            {
                return 0;
            }
        }

        return total;
    }
}
