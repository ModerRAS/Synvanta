namespace MyGardenWorld.Rules.ResidentOrders;

public sealed record ResidentBoardCounts(int? Ordinary105, int? Silk109, int? Decor116);

public sealed record ResidentMilestoneTier(int Target, int Threshold);

public sealed record ResidentMilestoneEvaluation(
    bool CanAttemptAny,
    IReadOnlyList<int> ClaimableTargets,
    IReadOnlyDictionary<int, string> BlockedReasons,
    string GlobalReason);

/// <summary>
/// Pure default-off resident-order milestone eligibility (R-10/R-11/R-12). Progress is the
/// client mapping cntMap[105] + max(cntMap[109]-1, 0) + max(cntMap[116]-1, 0); thresholds come
/// only from injected config (never the 15/30/45/60 fallback). Panel entry is required;
/// unknown counts, missing/invalid config, received tiers, below-threshold tiers and 10-minute
/// per-tier failure cooldowns block; at most 4 attempts per cycle. Pure only: no request.
/// </summary>
public static class ResidentOrderMilestoneRules
{
    public const int MaxAttemptsPerCycle = 4;
    public const long FailureCooldownMs = 10 * 60 * 1000;
    public const string ReasonDisabled = "resident-milestone-disabled";
    public const string ReasonPanelNotEntered = "resident-milestone-panel-not-entered";
    public const string ReasonCountsUnknown = "resident-milestone-counts-unknown";
    public const string ReasonConfigMissing = "resident-milestone-config-missing";
    public const string ReasonConfigInvalid = "resident-milestone-config-invalid";
    public const string ReasonCycleLimit = "resident-milestone-cycle-limit";
    public const string ReasonAlreadyReceived = "resident-milestone-already-received";
    public const string ReasonBelowThreshold = "resident-milestone-below-threshold";
    public const string ReasonInCooldown = "resident-milestone-in-cooldown";
    public const string ReasonOk = "resident-milestone-ok";

    public static int? ProgressValue(ResidentBoardCounts? counts)
    {
        if (counts is null || counts.Ordinary105 is null || counts.Silk109 is null || counts.Decor116 is null) return null;
        return counts.Ordinary105.Value + Math.Max(counts.Silk109.Value - 1, 0) + Math.Max(counts.Decor116.Value - 1, 0);
    }

    public static ResidentMilestoneEvaluation Evaluate(
        bool enabled,
        bool panelEntered,
        ResidentBoardCounts? counts,
        IReadOnlyList<ResidentMilestoneTier>? tiers,
        IReadOnlyCollection<int>? recvIds,
        int cycleAttempts,
        long nowUnixMs,
        IReadOnlyDictionary<int, long>? failureCooldownUntilByTarget)
    {
        if (!enabled) return Global(ReasonDisabled);
        if (!panelEntered) return Global(ReasonPanelNotEntered);
        if (counts is null || counts.Ordinary105 is null || counts.Silk109 is null || counts.Decor116 is null)
            return Global(ReasonCountsUnknown);
        if (tiers is null || tiers.Count == 0) return Global(ReasonConfigMissing);
        if (recvIds is null || failureCooldownUntilByTarget is null || cycleAttempts < 0 || nowUnixMs < 0)
            return Global(ReasonConfigInvalid);
        var seen = new HashSet<int>();
        foreach (var tier in tiers)
        {
            if (tier is null || tier.Target < 1 || tier.Target > 4 || tier.Threshold <= 0 || !seen.Add(tier.Target))
                return Global(ReasonConfigInvalid);
        }
        if (cycleAttempts >= MaxAttemptsPerCycle) return Global(ReasonCycleLimit);

        var progress = ProgressValue(counts)!.Value;
        var claimable = new List<int>();
        var blocked = new Dictionary<int, string>();
        foreach (var tier in tiers.OrderBy(t => t.Target))
        {
            if (recvIds.Contains(tier.Target)) { blocked[tier.Target] = ReasonAlreadyReceived; continue; }
            if (failureCooldownUntilByTarget.TryGetValue(tier.Target, out var until) && until > nowUnixMs)
            { blocked[tier.Target] = ReasonInCooldown; continue; }
            if (progress < tier.Threshold) { blocked[tier.Target] = ReasonBelowThreshold; continue; }
            claimable.Add(tier.Target);
        }
        var remaining = MaxAttemptsPerCycle - cycleAttempts;
        if (claimable.Count > remaining) claimable.RemoveRange(remaining, claimable.Count - remaining);
        return new(claimable.Count > 0, claimable, blocked, claimable.Count > 0 ? ReasonOk : ReasonBelowThreshold);
    }

    private static ResidentMilestoneEvaluation Global(string reason) =>
        new(false, Array.Empty<int>(), new Dictionary<int, string>(), reason);
}