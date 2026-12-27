using System.Globalization;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopRefreshWindowTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    [Fact]
    public void Default_window_is_local_2350_inclusive_until_midnight_exclusive()
    {
        var before = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T15:49:59Z"), Utc8);
        Assert.True(before.WindowValid);
        Assert.False(before.IsOpen);
        Assert.Equal(MaterialShopRefreshWindowRules.ReasonOutside, before.Reason);
        Assert.Equal(new DateOnly(2026, 12, 27), before.LocalDate);
        Assert.Equal(1430, before.StartMinuteOfDay);
        Assert.Equal(1440, before.EndMinuteOfDay);

        var start = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T15:50:00Z"), Utc8);
        Assert.True(start.IsOpen);
        Assert.Equal(MaterialShopRefreshWindowRules.ReasonOpen, start.Reason);
        Assert.Equal(new DateOnly(2026, 12, 27), start.LocalDate);
        var lastSecond = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T15:59:59Z"), Utc8);
        Assert.True(lastSecond.IsOpen);
        var midnight = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T16:00:00Z"), Utc8);
        Assert.False(midnight.IsOpen);
        Assert.Equal(new DateOnly(2026, 12, 28), midnight.LocalDate);
    }

    [Fact]
    public void Explicit_window_keeps_left_closed_right_open_boundaries_without_utc_or_machine_timezone_assumption()
    {
        Assert.False(MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T00:29:59Z"), Utc8, "08:30", "09:00").IsOpen);
        Assert.True(MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T00:30:00Z"), Utc8, "08:30", "09:00").IsOpen);
        Assert.True(MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T00:59:59Z"), Utc8, "08:30", "09:00").IsOpen);
        Assert.False(MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T01:00:00Z"), Utc8, "08:30", "09:00").IsOpen);
        Assert.False(MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T00:45:00Z"), TimeZoneInfo.Utc, "08:30", "09:00").IsOpen);
    }

    [Fact]
    public void Missing_config_uses_defaults_while_invalid_explicit_bounds_or_clock_never_open()
    {
        var nullDefaults = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T15:55:00Z"), Utc8, null, null);
        Assert.True(nullDefaults.IsOpen);
        Assert.False(MaterialShopRefreshWindowRules.TryParseClock("7:30", out _));
        Assert.False(MaterialShopRefreshWindowRules.TryParseClock("24:01", out _));
        Assert.False(MaterialShopRefreshWindowRules.TryParseClock("12:60", out _));
        Assert.False(MaterialShopRefreshWindowRules.TryParseClock("ab:cd", out _));
        Assert.True(MaterialShopRefreshWindowRules.TryParseClock("24:00", out var end));
        Assert.Equal(1440, end);
        foreach (var (start, finish) in new (string, string)[] { ("24:00", "24:00"), ("09:00", "09:00"), ("10:00", "09:00"), ("bad", "24:00"), ("08:00", "25:00") })
        {
            var invalid = MaterialShopRefreshWindowRules.Evaluate(Unix("2026-12-27T15:55:00Z"), Utc8, start, finish);
            Assert.False(invalid.WindowValid);
            Assert.False(invalid.IsOpen);
            Assert.Equal(MaterialShopRefreshWindowRules.ReasonInvalid, invalid.Reason);
            Assert.Null(invalid.LocalDate);
        }
        Assert.Equal(MaterialShopRefreshWindowRules.ReasonClockInvalid,
            MaterialShopRefreshWindowRules.Evaluate(0, Utc8).Reason);
    }
}
