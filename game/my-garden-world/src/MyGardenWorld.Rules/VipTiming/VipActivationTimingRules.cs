namespace MyGardenWorld.Rules.VipTiming;

public sealed record VipActivationTimingPolicy(bool Enabled = false);

public sealed record VipActivationTimingEvidence(long NowUnixMs, long WindowEndUnixMs, VipFactState VipActive);

public sealed record VipActivationTimingEligibility(bool Eligible, string Reason, long? RemainingBeforeEndMs);

/// <summary>
/// Pure necessary timing gate for the experimental card-activation bridge. Default disabled; passing never
/// authorizes use of card 1008, proves a 24 hour entitlement or demonstrates actual post-switch coverage.
/// </summary>
public static class VipActivationTimingRules
{
    public const long RequiredPostSwitchCoverageMs = 30 * 60 * 1000;
    public const long MinBeforeEndMs = 30 * 60 * 1000;
    public const long MaxBeforeEndMs = 4 * 60 * 60 * 1000;
    public const long AssumedActivationDurationMs = 24 * 60 * 60 * 1000;

    public static VipActivationTimingEligibility Evaluate(VipActivationTimingPolicy? policy, VipActivationTimingEvidence? evidence)
    {
        if (policy is null) return Blocked("vip-activation-policy-missing", null);
        if (!policy.Enabled) return Blocked("vip-activation-disabled", null);
        if (evidence is null) return Blocked("vip-activation-evidence-missing", null);
        if (evidence.VipActive == VipFactState.Yes) return Blocked("vip-activation-already-active", null);
        if (evidence.VipActive != VipFactState.No) return Blocked("vip-activation-state-unknown", null);
        if (evidence.NowUnixMs <= 0 || evidence.WindowEndUnixMs <= 0) return Blocked("vip-activation-time-invalid", null);
        if (evidence.WindowEndUnixMs <= evidence.NowUnixMs) return Blocked("vip-activation-window-ended-or-invalid", null);
        var remaining = evidence.WindowEndUnixMs - evidence.NowUnixMs;
        if (remaining < MinBeforeEndMs || remaining > MaxBeforeEndMs) return Blocked("vip-activation-outside-window", remaining);
        if (evidence.NowUnixMs > long.MaxValue - AssumedActivationDurationMs
            || evidence.WindowEndUnixMs > long.MaxValue - RequiredPostSwitchCoverageMs) return Blocked("vip-activation-coverage-unknown", remaining);
        if (evidence.NowUnixMs + AssumedActivationDurationMs < evidence.WindowEndUnixMs + RequiredPostSwitchCoverageMs)
            return Blocked("vip-activation-assumed-coverage-insufficient", remaining);
        return new(true, "vip-activation-timing-necessary-gate-candidate", remaining);
    }

    private static VipActivationTimingEligibility Blocked(string reason, long? remaining) => new(false, reason, remaining);
}
