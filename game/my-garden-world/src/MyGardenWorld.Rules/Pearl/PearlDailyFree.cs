using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyGardenWorld.Rules.Pearl;

/// <summary>Daily-free is one independent write line and is disabled by default.</summary>
public sealed record PearlDailyFreePolicy(bool Enabled);

public sealed record PearlDailyFreePlannedRequest(string Interface, JsonObject Args)
{
    public const string RecvDailyFreeInterface = "gs.pearl.recvDailyFree";

    public static PearlDailyFreePlannedRequest Create() =>
        new(RecvDailyFreeInterface, new JsonObject());
}

/// <summary>
/// Pure single-action preflight for the pearl daily-free ledger. It never persists an attempt, sends a request,
/// verifies a reward, or handles hire/place collection/video lines.
/// </summary>
public sealed record PearlDailyFreePlan(
    string Phase,
    IReadOnlyList<string> Reasons,
    long? RecvDailyDateUnixMs,
    string? ReceivedLocalDay,
    string? NowLocalDay,
    PearlDailyFreePlannedRequest? PlannedRequest,
    bool WritesSupported,
    bool DurableIntentSupported);

public static class PearlDailyFreePlanner
{
    public const string PhaseBlocked = "plan-blocked";
    public const string PhaseReady = "ready";
    public const string ReasonDisabled = "pearl-daily-free-disabled";
    public const string ReasonLedgerMissing = "pearl-daily-free-ledger-missing";
    public const string ReasonDateUnknown = "pearl-daily-free-ledger-date-unknown";
    public const string ReasonAlreadyReceived = "pearl-daily-free-already-received-today";
    public const string ReasonClockInvalid = "pearl-daily-free-clock-invalid";

    public static PearlDailyFreePlan Plan(
        JsonNode? syncValue,
        PearlDailyFreePolicy? policy,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (policy is null || !policy.Enabled)
        {
            return Blocked(ReasonDisabled);
        }

        if (nowUnixMs <= 0 || !TryLocalDay(nowUnixMs, timeZone, out var today))
        {
            return Blocked(ReasonClockInvalid);
        }

        if (syncValue is not JsonObject root
            || root["pearlTot"] is not JsonObject total
            || total["pearl"] is not JsonObject ledger)
        {
            return Blocked(ReasonLedgerMissing);
        }

        if (!ledger.TryGetPropertyValue("recvDailyDate", out var dateNode)
            || !TryParseExplicitDate(dateNode, out var receivedAtMs)
            || !TryLocalDay(receivedAtMs, timeZone, out var receivedDay))
        {
            return Blocked(ReasonDateUnknown);
        }

        if (receivedDay == today)
        {
            return new PearlDailyFreePlan(
                PhaseBlocked,
                [ReasonAlreadyReceived],
                receivedAtMs,
                receivedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                null,
                false,
                false);
        }

        return new PearlDailyFreePlan(
            PhaseReady,
            Array.Empty<string>(),
            receivedAtMs,
            receivedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            PearlDailyFreePlannedRequest.Create(),
            false,
            false);
    }

    /// <summary>Accepts explicit-offset ISO date text or positive integral Unix milliseconds; rejects date-only/digits text.</summary>
    public static bool TryParseExplicitDate(JsonNode? node, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<string>(out var text))
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0
                || !Regex.IsMatch(trimmed, @"(?:[zZ]|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)
                || !DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                return false;
            }

            return TryToPositiveUnixMilliseconds(parsed, out unixMilliseconds);
        }

        if (value.TryGetValue<long>(out var integer))
        {
            return FromNumeric(integer, out unixMilliseconds);
        }

        if (value.TryGetValue<int>(out var small))
        {
            return FromNumeric(small, out unixMilliseconds);
        }

        return value.TryGetValue<double>(out var real) && FromNumeric(real, out unixMilliseconds);
    }

    private static bool FromNumeric(double value, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        if (!double.IsFinite(value) || value <= 0 || Math.Truncate(value) != value || value > long.MaxValue)
        {
            return false;
        }

        var candidate = (long)value;
        return TryToPositiveUnixMilliseconds(candidate, out unixMilliseconds);
    }

    private static bool TryToPositiveUnixMilliseconds(DateTimeOffset parsed, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        try
        {
            var value = parsed.ToUnixTimeMilliseconds();
            if (value <= 0)
            {
                return false;
            }

            unixMilliseconds = value;
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool TryToPositiveUnixMilliseconds(long value, out long unixMilliseconds)
    {
        unixMilliseconds = 0;
        try
        {
            var candidate = DateTimeOffset.FromUnixTimeMilliseconds(value);
            if (value <= 0 || candidate.ToUnixTimeMilliseconds() != value)
            {
                return false;
            }

            unixMilliseconds = value;
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    internal static bool TryLocalDay(long unixMilliseconds, TimeZoneInfo timeZone, out DateOnly day)
    {
        day = default;
        try
        {
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds), timeZone);
            day = DateOnly.FromDateTime(local.DateTime);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    private static PearlDailyFreePlan Blocked(string reason) =>
        new(PhaseBlocked, [reason], null, null, null, null, false, false);
}
