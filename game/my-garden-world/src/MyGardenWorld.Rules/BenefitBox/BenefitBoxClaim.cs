using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.BenefitBox;

/// <summary>Default-disabled snapshot policy. Explicit values must be integers 1..8; invalid values reject instead of amplifying the budget.</summary>
public sealed record BenefitBoxClaimPolicy(bool Enabled, int MaxActionsPerCycle = BenefitBoxClaimPlanner.DefaultMaxActionsPerCycle)
{
    public bool IsValidMaxActionsPerCycle => MaxActionsPerCycle is >= 1 and <= BenefitBoxClaimPlanner.DefaultMaxActionsPerCycle;
    public int EffectiveMaxActionsPerCycle => IsValidMaxActionsPerCycle ? MaxActionsPerCycle : 0;
}

public sealed record BenefitBoxPlannedDraw(string Interface)
{
    public const string DrawInterface = "gs.benefitBox.draw";
    public static BenefitBoxPlannedDraw Create() => new(DrawInterface);
}

/// <summary>
/// Pure preflight proposals only. Every draw is empty-argument and must be revisited one at a time after an
/// authoritative refresh; this report is not a batch send instruction or durable permission.
/// </summary>
public sealed record BenefitBoxPlanReport(
    bool PreflightOnly,
    bool WritesSupported,
    bool DurableIntentSupported,
    string Phase,
    string? Reason,
    BenefitBoxStatusReport? Status,
    IReadOnlyList<BenefitBoxPlannedDraw> ProposedDraws,
    int EffectiveMaxActionsPerCycle);

public static class BenefitBoxClaimPlanner
{
    public const int DefaultMaxActionsPerCycle = 8;
    public const string PhaseBlocked = "plan-blocked";
    public const string PhaseIdle = "idle";
    public const string PhaseReady = "preflight-ready";
    public const string ReasonDisabled = "benefit-box-disabled";
    public const string ReasonSubmittingCooldown = "benefit-box-failure-cooldown";
    public const string ReasonPolicyInvalid = "benefit-box-policy-invalid";

    /// <summary>
    /// caller supplies cooldownUntilUnixMs from its own failure handling; this pure function does not persist it.
    /// A value greater than now blocks the interface; null/past is not evidence that no durable cooldown exists.
    /// </summary>
    public static BenefitBoxPlanReport Plan(
        JsonNode? syncValue,
        BenefitBoxConfig? config,
        long nowUnixMs,
        BenefitBoxClaimPolicy? policy,
        long? cooldownUntilUnixMs = null)
    {
        var effectivePolicy = policy ?? new BenefitBoxClaimPolicy(false);
        if (!effectivePolicy.Enabled)
            return Blocked(ReasonDisabled, null, effectivePolicy);
        if (!effectivePolicy.IsValidMaxActionsPerCycle)
            return Blocked(ReasonPolicyInvalid, null, effectivePolicy);
        var status = BenefitBoxStatusReader.Read(syncValue, config, nowUnixMs);
        if (!status.LedgerKnown)
            return Blocked(status.Reason ?? "benefit-box-status-unknown", status, effectivePolicy);
        if (cooldownUntilUnixMs is { } cooldown && cooldown > nowUnixMs)
            return Blocked(ReasonSubmittingCooldown, status, effectivePolicy);
        var count = Math.Min(status.AvailableCount, effectivePolicy.EffectiveMaxActionsPerCycle);
        if (count <= 0)
            return new BenefitBoxPlanReport(true, false, false, PhaseIdle, null, status, [], effectivePolicy.EffectiveMaxActionsPerCycle);
        var draws = Enumerable.Range(0, count).Select(static _ => BenefitBoxPlannedDraw.Create()).ToArray();
        return new BenefitBoxPlanReport(true, false, false, PhaseReady, null, status, draws,
            effectivePolicy.EffectiveMaxActionsPerCycle);
    }

    private static BenefitBoxPlanReport Blocked(string reason, BenefitBoxStatusReport? status, BenefitBoxClaimPolicy policy) =>
        new(true, false, false, PhaseBlocked, reason, status, [], policy.EffectiveMaxActionsPerCycle);
}
