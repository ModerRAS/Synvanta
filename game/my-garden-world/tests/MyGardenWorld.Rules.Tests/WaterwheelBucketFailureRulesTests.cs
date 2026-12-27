using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelBucketFailureRulesTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private const long Now = 1_700_000_000_000L;

    [Fact]
    public void Three_failures_for_same_local_day_and_bucket_back_off_60s_then_120s_then_exhaust()
    {
        var first = WaterwheelBucketFailureRules.Record(null, 7, Now, Utc8);
        Assert.True(first.Recorded);
        Assert.Null(first.Reason);
        Assert.Equal(new WaterwheelBucketFailureState("2023-11-15", 7, 1, Now + 60_000), first.State);
        Assert.True(WaterwheelBucketFailureRules.IsPending(first.State, 7, Now, Utc8));
        Assert.True(WaterwheelBucketFailureRules.IsPending(first.State, 7, Now + 59_999, Utc8));
        Assert.False(WaterwheelBucketFailureRules.IsPending(first.State, 7, Now + 60_000, Utc8));

        var second = WaterwheelBucketFailureRules.Record(first.State, 7, Now + 60_000, Utc8);
        Assert.Equal(2, second.State!.FailureCount);
        Assert.Equal(Now + 60_000 + 120_000, second.State.RetryAfterUnixMs);
        Assert.False(WaterwheelBucketFailureRules.IsPending(second.State, 7, Now + 180_000, Utc8));

        var third = WaterwheelBucketFailureRules.Record(second.State, 7, Now + 180_000, Utc8);
        Assert.Equal(3, third.State!.FailureCount);
        Assert.Null(third.State.RetryAfterUnixMs);
        Assert.True(WaterwheelBucketFailureRules.IsPending(third.State, 7, Now + 36_000_000, Utc8));
        Assert.False(WaterwheelBucketFailureRules.IsPending(third.State, 7, Now + 86_400_000, Utc8));
        Assert.Equal(3, WaterwheelBucketFailureRules.Record(third.State, 7, Now + 180_001, Utc8).State!.FailureCount);
    }

    [Fact]
    public void Day_or_bucket_change_resets_count_and_explicit_timezone_controls_day_key()
    {
        var first = WaterwheelBucketFailureRules.Record(null, 7, Now, Utc8).State!;
        Assert.Equal("2023-11-15", first.DayKey);
        var otherBucket = WaterwheelBucketFailureRules.Record(first, 8, Now + 1, Utc8).State!;
        Assert.Equal(8, otherBucket.BucketNo);
        Assert.Equal(1, otherBucket.FailureCount);
        Assert.False(WaterwheelBucketFailureRules.IsPending(first, 8, Now + 1, Utc8));
        Assert.Equal("2023-11-16", WaterwheelBucketFailureRules.Record(null, 7, Now + 64_800_000, Utc8).State!.DayKey);
        var nextDay = WaterwheelBucketFailureRules.Record(first, 7, Now + 64_800_000, Utc8).State!;
        Assert.Equal(1, nextDay.FailureCount);
        Assert.Equal("2023-11-16", nextDay.DayKey);
    }

    [Fact]
    public void Invalid_state_bucket_or_clock_never_mutates_previous_or_reports_pending()
    {
        var valid = WaterwheelBucketFailureRules.Record(null, 7, Now, Utc8).State!;
        Assert.Same(valid, WaterwheelBucketFailureRules.Record(valid, 0, Now, Utc8).State);
        Assert.False(WaterwheelBucketFailureRules.Record(valid, 0, Now, Utc8).Recorded);
        Assert.Equal("waterwheel-clock-invalid", WaterwheelBucketFailureRules.Record(valid, 7, 0, Utc8).Reason);
        WaterwheelBucketFailureState[] bad =
        [
            valid with { DayKey = "2023-1-1" }, valid with { BucketNo = 0 }, valid with { FailureCount = 0 },
            valid with { FailureCount = 4 }, valid with { RetryAfterUnixMs = null },
            valid with { FailureCount = 3, RetryAfterUnixMs = Now }, valid with { RetryAfterUnixMs = -1 },
        ];
        foreach (var state in bad)
        {
            var result = WaterwheelBucketFailureRules.Record(state, 7, Now, Utc8);
            Assert.False(result.Recorded);
            Assert.Equal("waterwheel-failure-state-invalid", result.Reason);
            Assert.Same(state, result.State);
            Assert.False(WaterwheelBucketFailureRules.IsPending(state, 7, Now, Utc8));
        }
        Assert.Equal(1, valid.FailureCount);
        Assert.Equal(Now + 60_000, valid.RetryAfterUnixMs);
    }
}
