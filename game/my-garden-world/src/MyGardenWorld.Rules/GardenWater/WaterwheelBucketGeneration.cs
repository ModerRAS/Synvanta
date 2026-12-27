using System.Globalization;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Immutable local generation estimate for one explicit local day. Not proof that a server bucket exists.</summary>
public sealed record WaterwheelBucketGenerationState(
    string DayKey,
    long StoredBucketCount,
    long? NextGenerationAtUnixMs,
    long LastObservedAtUnixMs);

public sealed record WaterwheelBucketGenerationPlan(
    bool Valid,
    bool Changed,
    string? Reason,
    WaterwheelBucketGenerationState? State,
    long GeneratedBucketCount,
    long StorageCapacity,
    bool ClockRolledBack);

/// <summary>Deterministic lazy local bucket timer. Never persists, claims, skips, or selects rewards.</summary>
public static class WaterwheelBucketGenerationRules
{
    public static WaterwheelBucketGenerationPlan Plan(
        WaterwheelBucketGenerationState? previous,
        long remainingDailyClaimCount,
        WaterwheelStaticConfig? config,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (config is null || !config.Available) return Invalid("waterwheel-config-unavailable");
        if (remainingDailyClaimCount < 0 || remainingDailyClaimCount > config.BucketGetMax) return Invalid("waterwheel-remaining-invalid");
        if (!WaterwheelBucketFailureRules.TryDayKey(nowUnixMs, timeZone, out var today)) return Invalid("waterwheel-clock-invalid");
        long cadence;
        try { cadence = checked(config.BucketCreateSeconds * 1000); }
        catch (OverflowException) { return Invalid("waterwheel-config-cadence-overflow"); }
        var capacity = Math.Min(config.BucketExistMax, remainingDailyClaimCount);
        if (previous is not null && !IsValidState(previous)) return Invalid("waterwheel-generation-state-invalid");
        if (previous is not null && nowUnixMs < previous.LastObservedAtUnixMs)
            return new(true, false, "waterwheel-clock-rollback", previous, 0, capacity, true);

        long? initialNext;
        try { initialNext = capacity > 0 ? checked(nowUnixMs + cadence) : null; }
        catch (OverflowException) { return Invalid("waterwheel-generation-arithmetic-overflow"); }
        if (previous is null || previous.DayKey != today)
            return new(true, true, null, new(today, 0, initialNext, nowUnixMs), 0, capacity, false);

        var stored = Math.Min(previous.StoredBucketCount, capacity);
        var next = previous.NextGenerationAtUnixMs;
        long generated = 0;
        if (stored >= capacity || capacity == 0)
        {
            next = null;
        }
        else if (next is null)
        {
            next = initialNext;
        }
        else if (nowUnixMs >= next.Value)
        {
            var due = (nowUnixMs - next.Value) / cadence + 1;
            var headroom = capacity - stored;
            generated = Math.Min(due, headroom);
            stored += generated;
            try
            {
                next = stored >= capacity ? null : checked(next.Value + checked(due * cadence));
            }
            catch (OverflowException) { return Invalid("waterwheel-generation-arithmetic-overflow"); }
        }
        var state = new WaterwheelBucketGenerationState(today, stored, next, nowUnixMs);
        return new(true, state != previous, null, state, generated, capacity, false);
    }

    private static bool IsValidState(WaterwheelBucketGenerationState state)
    {
        if (state.DayKey.Length != 10 || !DateOnly.TryParseExact(state.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        if (state.StoredBucketCount < 0 || state.LastObservedAtUnixMs <= 0) return false;
        return state.NextGenerationAtUnixMs is not { } next || next > state.LastObservedAtUnixMs;
    }

    private static WaterwheelBucketGenerationPlan Invalid(string reason) => new(false, false, reason, null, 0, 0, false);
}
