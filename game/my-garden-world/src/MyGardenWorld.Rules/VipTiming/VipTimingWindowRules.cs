namespace MyGardenWorld.Rules.VipTiming;

public sealed record VipTimingUseCardPolicy(bool Enabled = false, int WindowStartMinute = 1200, int WindowEndMinute = 1380);

public sealed record VipTimingWindowDecision(bool InConfiguredWindow, bool EnabledForFurtherChecks, string Reason);

/// <summary>
/// Pure default-off VIP use-card window check only. It does not inspect inventory, authoritative VIP state,
/// daily gift ledger, cooldowns, pending actions or other reward opportunities and cannot authorize gs.bag.use.
/// </summary>
public static class VipTimingWindowRules
{
    public const int DefaultWindowStartMinute = 20 * 60;
    public const int DefaultWindowEndMinute = 23 * 60;
    public const int MinutesPerDay = 24 * 60;

    public static VipTimingWindowDecision Evaluate(VipTimingUseCardPolicy? policy, int localMinuteOfDay)
    {
        if (policy is null || policy.WindowStartMinute < 0 || policy.WindowEndMinute > MinutesPerDay
            || policy.WindowStartMinute >= policy.WindowEndMinute) return new(false, false, "vip-timing-window-policy-invalid");
        if (localMinuteOfDay is < 0 or >= MinutesPerDay) return new(false, false, "vip-timing-local-minute-invalid");
        if (!policy.Enabled) return new(false, false, "vip-timing-use-card-disabled");
        var inside = localMinuteOfDay >= policy.WindowStartMinute && localMinuteOfDay < policy.WindowEndMinute;
        return inside
            ? new(true, true, "vip-timing-inside-window-for-further-checks")
            : new(false, false, "vip-timing-outside-window");
    }
}
