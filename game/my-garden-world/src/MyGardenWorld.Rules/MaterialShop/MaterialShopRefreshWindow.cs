using System.Globalization;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Explicit-timezone, non-crossing local-day window. Only default/explicit strings are inputs; no env is read.</summary>
public static class MaterialShopRefreshWindowRules
{
    public const string DefaultStartText = "23:50";
    public const string DefaultEndText = "24:00";
    public const string ReasonOpen = "material-shop-window-open";
    public const string ReasonOutside = "material-shop-window-outside";
    public const string ReasonInvalid = "material-shop-window-config-invalid";
    public const string ReasonClockInvalid = "material-shop-window-clock-invalid";

    public static bool TryParseClock(string? text, out int minuteOfDay)
    {
        minuteOfDay = 0;
        if (text is null || text.Length != 5 || text[2] != ':' || !char.IsAsciiDigit(text[0]) || !char.IsAsciiDigit(text[1])
            || !char.IsAsciiDigit(text[3]) || !char.IsAsciiDigit(text[4])) return false;
        var hour = (text[0] - '0') * 10 + text[1] - '0';
        var minute = (text[3] - '0') * 10 + text[4] - '0';
        if (minute > 59 || hour > 24 || (hour == 24 && minute != 0)) return false;
        minuteOfDay = hour * 60 + minute;
        return true;
    }

    /// <summary>Null uses defaults; explicit invalid or start >= end makes the whole window invalid (no refresh).</summary>
    public static bool TryResolve(string? configuredStart, string? configuredEnd, out int startMinute, out int endMinute)
    {
        startMinute = endMinute = 0;
        if (!TryParseClock(configuredStart ?? DefaultStartText, out var start) || !TryParseClock(configuredEnd ?? DefaultEndText, out var end)
            || start >= end) return false;
        startMinute = start; endMinute = end; return true;
    }

    public static MaterialShopRefreshWindowReport Evaluate(long nowUnixMs, TimeZoneInfo timeZone, string? configuredStart = null, string? configuredEnd = null)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (!TryResolve(configuredStart, configuredEnd, out var startMinute, out var endMinute))
            return new(false, false, ReasonInvalid, null, null, startMinute, endMinute);
        DateTimeOffset local;
        try
        {
            if (nowUnixMs <= 0) return InvalidClock(startMinute, endMinute);
            local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException)
        {
            return InvalidClock(startMinute, endMinute);
        }
        var start = TimeSpan.FromMinutes(startMinute);
        var end = TimeSpan.FromMinutes(endMinute);
        var time = local.TimeOfDay;
        var open = time >= start && time < end;
        return new(true, open, open ? ReasonOpen : ReasonOutside, DateOnly.FromDateTime(local.DateTime), time, startMinute, endMinute);
    }

    private static MaterialShopRefreshWindowReport InvalidClock(int startMinute, int endMinute) =>
        new(false, false, ReasonClockInvalid, null, null, startMinute, endMinute);
}

public sealed record MaterialShopRefreshWindowReport(
    bool WindowValid,
    bool IsOpen,
    string Reason,
    DateOnly? LocalDate,
    TimeSpan? LocalTimeOfDay,
    int StartMinuteOfDay,
    int EndMinuteOfDay);
