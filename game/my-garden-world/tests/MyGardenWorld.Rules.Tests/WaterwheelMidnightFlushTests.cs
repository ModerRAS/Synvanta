using System.Globalization;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelMidnightFlushTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("wheel-flush-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    [Fact]
    public void Default_window_starts_inclusively_at_local_2230_and_remains_time_only_preflight()
    {
        var start = Unix("2026-12-31T14:30:00Z");
        var atBoundary = WaterwheelMidnightFlushRules.Evaluate(start, Utc8);
        Assert.True(atBoundary.Valid); Assert.True(atBoundary.Active); Assert.Null(atBoundary.Reason);
        Assert.Equal(90, atBoundary.WindowMinutes); Assert.Equal("2026-12-31", atBoundary.LocalDayKey); Assert.Equal(5_400_000, atBoundary.MillisecondsUntilReset);
        var justBefore = WaterwheelMidnightFlushRules.Evaluate(start - 1, Utc8);
        Assert.True(justBefore.Valid); Assert.False(justBefore.Active); Assert.Null(justBefore.Reason); Assert.Equal(5_400_001, justBefore.MillisecondsUntilReset);
        var inside = WaterwheelMidnightFlushRules.Evaluate(start + 1, Utc8);
        Assert.True(inside.Valid); Assert.True(inside.Active); Assert.Equal(5_399_999, inside.MillisecondsUntilReset);
        Assert.True(WaterwheelMidnightFlushRules.PreflightOnly); Assert.False(WaterwheelMidnightFlushRules.WritesSupported);
    }

    [Fact]
    public void Zero_window_disables_flush_and_negative_or_oversized_window_is_invalid()
    {
        var now = Unix("2026-12-31T14:30:00Z");
        var disabled = WaterwheelMidnightFlushRules.Evaluate(now, Utc8, 0);
        Assert.True(disabled.Valid); Assert.False(disabled.Active); Assert.Equal("waterwheel-flush-disabled", disabled.Reason); Assert.Null(disabled.MillisecondsUntilReset);
        var negative = WaterwheelMidnightFlushRules.Evaluate(now, Utc8, -1);
        Assert.False(negative.Valid); Assert.False(negative.Active); Assert.Equal("waterwheel-flush-window-invalid", negative.Reason); Assert.Null(negative.LocalDayKey);
        var huge = WaterwheelMidnightFlushRules.Evaluate(now, Utc8, long.MaxValue / 60_000 + 1);
        Assert.False(huge.Valid); Assert.Equal("waterwheel-flush-window-invalid", huge.Reason);
    }

    [Fact]
    public void Next_midnight_uses_injected_timezone_across_local_day_rollover()
    {
        var instant = Unix("2026-12-31T16:00:00Z");
        var inUtc8 = WaterwheelMidnightFlushRules.Evaluate(instant, Utc8);
        Assert.True(inUtc8.Valid); Assert.False(inUtc8.Active); Assert.Equal("2027-01-01", inUtc8.LocalDayKey);
        Assert.Equal(86_400_000L, inUtc8.MillisecondsUntilReset);
        var inUtc = WaterwheelMidnightFlushRules.Evaluate(instant, TimeZoneInfo.Utc);
        Assert.True(inUtc.Valid); Assert.False(inUtc.Active); Assert.Equal("2026-12-31", inUtc.LocalDayKey);
        Assert.Equal(28_800_000L, inUtc.MillisecondsUntilReset);
        Assert.False(WaterwheelMidnightFlushRules.Evaluate(instant, Utc8, 500).Active);
        Assert.True(WaterwheelMidnightFlushRules.Evaluate(instant - 1, Utc8, 500).Active);
        Assert.True(WaterwheelMidnightFlushRules.Evaluate(instant - 1, Utc8, 501).Active);
    }

    [Fact]
    public void Custom_window_begins_inclusively_when_remaining_equals_window()
    {
        var instant = Unix("2026-12-31T16:00:00Z");
        var exact = WaterwheelMidnightFlushRules.Evaluate(instant, TimeZoneInfo.Utc, 480);
        Assert.True(exact.Valid); Assert.True(exact.Active); Assert.Equal(480, exact.WindowMinutes); Assert.Equal(28_800_000, exact.MillisecondsUntilReset);
        Assert.False(WaterwheelMidnightFlushRules.Evaluate(instant, TimeZoneInfo.Utc, 479).Active);
        var noonUtc8 = Unix("2026-12-31T04:00:00Z");
        Assert.False(WaterwheelMidnightFlushRules.Evaluate(noonUtc8, Utc8, 719).Active);
        Assert.True(WaterwheelMidnightFlushRules.Evaluate(noonUtc8, Utc8, 720).Active);
    }

    [Fact]
    public void Invalid_clock_fails_closed_without_claiming_an_active_window()
    {
        foreach (var now in new[] { 0L, -1L, long.MaxValue })
        {
            var result = WaterwheelMidnightFlushRules.Evaluate(now, Utc8);
            Assert.False(result.Valid); Assert.False(result.Active); Assert.Equal("waterwheel-flush-clock-invalid", result.Reason);
            Assert.Null(result.LocalDayKey); Assert.Null(result.MillisecondsUntilReset);
        }
    }
}
