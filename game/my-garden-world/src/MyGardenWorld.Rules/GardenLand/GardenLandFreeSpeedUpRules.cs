namespace MyGardenWorld.Rules.GardenLand;

public sealed record GardenLandFreeSpeedUpPolicy(bool Enabled = false, long ThresholdMilliseconds = 59000);

public sealed record GardenLandFreeSpeedUpDecision(bool Eligible, string Reason, long? RemainingMilliseconds);

/// <summary>
/// Pure timing eligibility for a possible free speed-up. Default is disabled, and eligibility never proves that
/// the call is free or allowed by daily quota/experience; it does not construct or dispatch a request.
/// </summary>
public static class GardenLandFreeSpeedUpRules
{
    public const long DefaultThresholdMilliseconds = 59_000;
    public const long MaxThresholdMilliseconds = 60_000;

    public static GardenLandFreeSpeedUpDecision Evaluate(GardenLandFreeSpeedUpPolicy? policy, GardenLandStateRow? row, long nowUnixMs)
    {
        if (policy is null || policy.ThresholdMilliseconds is <= 0 or > MaxThresholdMilliseconds)
            return new(false, "garden-land-free-speedup-policy-invalid", null);
        if (!policy.Enabled) return new(false, "garden-land-free-speedup-disabled", null);
        if (nowUnixMs <= 0) return new(false, "garden-land-free-speedup-clock-invalid", null);
        if (row is null || row.LandId <= 0) return new(false, "garden-land-free-speedup-row-invalid", null);
        if (row.State != GardenLandStateRules.TimedState || row.Mature) return new(false, "garden-land-free-speedup-not-timed-growing", null);
        if (row.NextTimeUnixMs is not { } next || next <= 0) return new(false, "garden-land-free-speedup-next-time-unknown", null);
        if (next <= nowUnixMs) return new(false, "garden-land-free-speedup-not-within-window", null);
        var remaining = next - nowUnixMs;
        return remaining <= policy.ThresholdMilliseconds
            ? new(true, "garden-land-free-speedup-timing-candidate", remaining)
            : new(false, "garden-land-free-speedup-not-within-window", remaining);
    }
}
