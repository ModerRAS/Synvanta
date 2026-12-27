using System.Globalization;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Immutable in-memory receive-failure state for one explicit local day and bucket. No persistence exists.</summary>
public sealed record WaterwheelBucketFailureState(
    string DayKey,
    long BucketNo,
    int FailureCount,
    long? RetryAfterUnixMs);

public sealed record WaterwheelFailureRecording(
    bool Recorded,
    string? Reason,
    WaterwheelBucketFailureState? State);

/// <summary>Pure exponential backoff rules: 60s, 120s, then exhausted on the third failure for that bucket/day.</summary>
public static class WaterwheelBucketFailureRules
{
    public const long BaseBackoffMilliseconds = 60_000;
    public const long MaxBackoffMilliseconds = 30 * 60_000;
    public const int MaxAttempts = 3;

    public static bool TryDayKey(long nowUnixMs, TimeZoneInfo timeZone, out string dayKey)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        dayKey = string.Empty;
        try
        {
            if (nowUnixMs <= 0) return false;
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone);
            dayKey = DateOnly.FromDateTime(local.DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    public static WaterwheelFailureRecording Record(
        WaterwheelBucketFailureState? previous,
        long bucketNo,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (bucketNo <= 0) return new(false, "waterwheel-invalid-bucket-no", previous);
        if (!TryDayKey(nowUnixMs, timeZone, out var dayKey)) return new(false, "waterwheel-clock-invalid", previous);
        if (previous is not null && !IsValidState(previous)) return new(false, "waterwheel-failure-state-invalid", previous);
        var priorCount = previous is not null && previous.DayKey == dayKey && previous.BucketNo == bucketNo
            ? previous.FailureCount : 0;
        var count = Math.Min(MaxAttempts, priorCount + 1);
        long? retry = null;
        if (count < MaxAttempts)
        {
            var delay = Math.Min(BaseBackoffMilliseconds * (1L << (count - 1)), MaxBackoffMilliseconds);
            retry = nowUnixMs > long.MaxValue - delay ? long.MaxValue : nowUnixMs + delay;
        }
        return new(true, null, new WaterwheelBucketFailureState(dayKey, bucketNo, count, retry));
    }

    public static bool IsPending(
        WaterwheelBucketFailureState? state,
        long bucketNo,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        if (state is null || !IsValidState(state) || !TryDayKey(nowUnixMs, timeZone, out var dayKey)) return false;
        if (state.DayKey != dayKey || state.BucketNo != bucketNo) return false;
        return state.FailureCount == MaxAttempts || state.RetryAfterUnixMs is null
            || nowUnixMs < state.RetryAfterUnixMs.Value;
    }

    private static bool IsValidState(WaterwheelBucketFailureState state)
    {
        if (!DateOnly.TryParseExact(state.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || state.BucketNo <= 0 || state.FailureCount is < 1 or > MaxAttempts) return false;
        return state.FailureCount == MaxAttempts
            ? state.RetryAfterUnixMs is null
            : state.RetryAfterUnixMs is >= 0;
    }
}
