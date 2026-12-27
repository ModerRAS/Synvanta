using System.Globalization;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Time-window observation only. It never bypasses video credentials, sends, or claims a bucket.</summary>
public sealed record WaterwheelMidnightFlushWindow(
    bool Valid,
    bool Active,
    string? Reason,
    long WindowMinutes,
    string? LocalDayKey,
    long? MillisecondsUntilReset);

public static class WaterwheelMidnightFlushRules
{
    public const long DefaultWindowMinutes = 90;
    public const bool PreflightOnly = true;
    public const bool WritesSupported = false;

    public static WaterwheelMidnightFlushWindow Evaluate(long nowUnixMs, TimeZoneInfo timeZone, long windowMinutes = DefaultWindowMinutes)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (windowMinutes < 0 || windowMinutes > long.MaxValue / 60_000) return Invalid("waterwheel-flush-window-invalid", windowMinutes);
        if (!WaterwheelBucketFailureRules.TryDayKey(nowUnixMs, timeZone, out var localDay)) return Invalid("waterwheel-flush-clock-invalid", windowMinutes);
        if (windowMinutes == 0) return new(true, false, "waterwheel-flush-disabled", 0, localDay, null);
        try
        {
            var localNow = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone);
            var nextLocalMidnight = localNow.Date.AddDays(1);
            var nextUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextLocalMidnight, DateTimeKind.Unspecified), timeZone);
            var nextMidnightMs = new DateTimeOffset(nextUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var remaining = nextMidnightMs - nowUnixMs;
            if (remaining < 0) return Invalid("waterwheel-flush-next-midnight-invalid", windowMinutes);
            return new(true, remaining <= checked(windowMinutes * 60_000), null, windowMinutes, localDay, remaining);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or OverflowException or InvalidTimeZoneException)
        {
            return Invalid("waterwheel-flush-clock-invalid", windowMinutes);
        }
    }

    private static WaterwheelMidnightFlushWindow Invalid(string reason, long windowMinutes) =>
        new(false, false, reason, windowMinutes, null, null);
}
