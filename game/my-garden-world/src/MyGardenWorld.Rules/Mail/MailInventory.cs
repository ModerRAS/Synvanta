using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Mail;

public sealed record MailActionIdentity(long MsId, long AllId)
{
    public string Key => MsId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ":" + AllId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Read-only mail inventory observation. Null ExclusionReason means only "not excluded by local fields".</summary>
public sealed record MailScanItem(
    MailActionIdentity Identity,
    bool IdentityValid,
    string Decision,
    string? ExclusionReason);

/// <summary>
/// Structural mail-list scan only. It never creates a request, does not load c_mail/c_rwd, does not apply
/// refund-template checks, expiry ordering, experience guard, cooldown, persistence, or any dispatch authorization.
/// </summary>
public sealed record MailInventoryReport(
    bool ListKnown,
    bool ScanOnly,
    bool RequestAttempted,
    bool WritesSupported,
    bool ClaimEligibilitySupported,
    bool TemplateRefundCheckApplied,
    string Phase,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<MailScanItem> Items,
    IReadOnlyList<MailActionIdentity> LocallyNotExcludedIdentities);

/// <summary>
/// Pure structural inventory of mailTot/$mailTot list/mailAll/map. It classifies only guards visible on the
/// mail object itself and deliberately never calls the result claimable or plans gs.mail.pick.
/// </summary>
public static class MailInventoryScanner
{
    private static readonly string[] PaymentFields =
        ["cost", "price", "needRchg", "rchgId", "needPay", "payCost", "payReward"];
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    public static MailInventoryReport Scan(JsonNode? syncValue, MailTemplateConfig? config = null)
    {
        if (!TryGetMailTot(syncValue, out var tot, out var error))
        {
            return Blocked(error!);
        }

        var entries = new List<JsonNode?>();
        if (tot is JsonArray array)
        {
            entries.AddRange(array);
        }
        else if (tot is JsonObject obj)
        {
            foreach (var name in new[] { "list", "mailAll" })
            {
                if (!obj.TryGetPropertyValue(name, out var node))
                {
                    continue;
                }

                if (node is not JsonArray list)
                {
                    return Blocked("mail-list-shape-invalid");
                }

                entries.AddRange(list);
            }

            if (obj.TryGetPropertyValue("map", out var mapNode))
            {
                if (mapNode is not JsonObject map)
                {
                    return Blocked("mail-map-shape-invalid");
                }

                entries.AddRange(map.Select(static pair => pair.Value));
            }

            if (!obj.ContainsKey("list") && !obj.ContainsKey("mailAll") && !obj.ContainsKey("map"))
            {
                return Blocked("mail-list-unavailable");
            }
        }
        else
        {
            return Blocked("mail-list-shape-invalid");
        }

        var items = new List<MailScanItem>();
        var notExcluded = new List<MailActionIdentity>();
        var seen = new HashSet<MailActionIdentity>();
        foreach (var node in entries)
        {
            if (node is not JsonObject mail)
            {
                return Blocked("mail-entry-invalid");
            }

            if (!TryIdentity(mail, out var identity, out var identityReason))
            {
                items.Add(new MailScanItem(new MailActionIdentity(0, 0), false, "skip", identityReason));
                continue;
            }

            if (!seen.Add(identity))
            {
                continue;
            }

            var reason = LocalExclusion(mail, config is { Available: true } ? config : null);
            if (reason is null)
            {
                items.Add(new MailScanItem(identity, true, "inspect-only", null));
                notExcluded.Add(identity);
            }
            else
            {
                items.Add(new MailScanItem(identity, true, "skip", reason));
            }
        }

        return new MailInventoryReport(
            true, true, false, false, false, config is { Available: true }, "scan-observed", Array.Empty<string>(), items, notExcluded);
    }

    public static bool TryGetMailTot(JsonNode? syncValue, out JsonNode? tot, out string? error)
    {
        tot = null;
        error = null;
        if (syncValue is not JsonObject root
            || (!root.TryGetPropertyValue("mailTot", out var primary)
                && !root.TryGetPropertyValue("$mailTot", out var alias)))
        {
            error = "mail-list-unavailable";
            return false;
        }

        var hasPrimary = root.TryGetPropertyValue("mailTot", out var p) && p is not null;
        var hasAlias = root.TryGetPropertyValue("$mailTot", out var a) && a is not null;
        if (hasPrimary && hasAlias && !JsonNode.DeepEquals(p, a))
        {
            error = "mail-tot-roots-conflict";
            return false;
        }

        tot = hasPrimary ? p : hasAlias ? a : null;
        if (tot is not JsonObject and not JsonArray)
        {
            error = "mail-list-shape-invalid";
            return false;
        }

        return true;
    }

    internal static bool TryIdentity(JsonObject mail, out MailActionIdentity identity, out string? reason)
    {
        identity = null!;
        reason = null;
        var allValid = TryOptionalNonNegativeInteger(mail, "allId", out var rawAll);
        var msValid = TryOptionalNonNegativeInteger(mail, "msId", out var rawMs);
        if (!allValid || !msValid)
        {
            reason = "mail-identity-invalid";
            return false;
        }

        var allId = rawAll ?? 0;
        if (allId > 0)
        {
            identity = new MailActionIdentity(0, allId);
            return true;
        }

        var msId = rawMs ?? 0;
        if (msId <= 0)
        {
            reason = "mail-identity-invalid";
            return false;
        }

        identity = new MailActionIdentity(msId, 0);
        return true;
    }

    private static string? LocalExclusion(JsonObject mail, MailTemplateConfig? config)
    {
        if (!TryOptionalBool(mail, "isDel", out var isDel) || !TryOptionalBool(mail, "isPick", out var isPick))
        {
            return "mail-flags-invalid";
        }

        if (isDel == true)
        {
            return "mail-deleted";
        }

        if (isPick == true)
        {
            return "mail-already-picked";
        }

        if (mail["items"] is not JsonArray { Count: > 0 } items)
        {
            return "mail-no-attachment";
        }

        if (PaymentFields.Any(field => mail.TryGetPropertyValue(field, out var value) && value is not null))
        {
            return "mail-requires-payment";
        }

        var hasNegative = false;
        foreach (var entry in items)
        {
            if (entry is not JsonArray row
                || row.Count < 2
                || row[0] is not JsonValue itemValue
                || !TryIntegral(itemValue, out var itemId)
                || itemId <= 0 || itemId > MaxSafeInteger
                || row[1] is not JsonValue countValue
                || !TryReal(countValue, out var count)
                || !double.IsFinite(count))
            {
                return "mail-item-invalid";
            }

            if (count < 0)
            {
                hasNegative = true;
            }
        }

        if (config is not null)
        {
            if (mail["tmpId"] is not JsonValue templateValue || !TryIntegral(templateValue, out var templateId) || templateId <= 0)
            {
                return "mail-template-unknown";
            }

            if (config.RefundTemplateIds.Contains(templateId))
            {
                return "mail-refund-or-negative";
            }
        }

        if (mail.TryGetPropertyValue("tmpKey", out var keyNode)
            && keyNode is JsonValue keyValue
            && keyValue.TryGetValue<string>(out var key)
            && key.Contains("refund", StringComparison.OrdinalIgnoreCase))
        {
            return "mail-refund-or-negative";
        }

        return hasNegative ? "mail-refund-or-negative" : null;
    }

    private static bool TryOptionalBool(JsonObject mail, string name, out bool? result)
    {
        result = null;
        if (!mail.TryGetPropertyValue(name, out var node) || node is null)
        {
            return true;
        }

        if (node is JsonValue value && value.TryGetValue<bool>(out var parsed))
        {
            result = parsed;
            return true;
        }

        return false;
    }

    private static bool TryOptionalNonNegativeInteger(JsonObject mail, string name, out long? result)
    {
        result = null;
        if (!mail.TryGetPropertyValue(name, out var node) || node is null)
        {
            return true;
        }

        if (node is JsonValue value
            && TryIntegral(value, out var parsed)
            && parsed is >= 0 and <= MaxSafeInteger)
        {
            result = parsed;
            return true;
        }

        return false;
    }

    private static bool TryReal(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<double>(out number))
        {
            return true;
        }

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

    private static bool TryIntegral(JsonValue value, out long number)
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
            || !double.IsFinite(real) || Math.Truncate(real) != real
            || real < long.MinValue || real > long.MaxValue)
        {
            return false;
        }

        number = (long)real;
        return true;
    }

    private static MailInventoryReport Blocked(string reason) =>
        new(false, true, false, false, false, false, "scan-blocked", [reason],
            Array.Empty<MailScanItem>(), Array.Empty<MailActionIdentity>());
}
