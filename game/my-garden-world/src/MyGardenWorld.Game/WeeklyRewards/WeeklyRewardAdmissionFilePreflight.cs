using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public sealed record WeeklyRewardAdmissionFilePreflightResult(
    bool Evaluated,
    string? Error,
    WeeklyRewardRoundState? Budget,
    WeeklyRewardActionCooldown? Cooldown,
    WeeklyRewardDecision? Eligibility,
    WeeklyRewardAdmissionDecision? Admission);

/// <summary>
/// Read-only composition of one family's pure eligibility, action-to-evidence target binding, explicit budget and
/// cooldown files, and caller-supplied time. No reservation is written and neither file read is leased or atomic.
/// </summary>
public static class WeeklyRewardAdmissionFilePreflight
{
    public static WeeklyRewardAdmissionFilePreflightResult EvaluateWeeklyActivity(WeeklyActivityRewardPolicy? policy, WeeklyActivityRewardEvidence? evidence, WeeklyRewardActionIdentity? action, long nowUnixMs, WeeklyRewardRoundBudgetFileStore? budgetStore, WeeklyRewardActionCooldownFileStore? cooldownStore)
    {
        var eligibility = WeeklyGrowthRewardEligibilityRules.Evaluate(policy, evidence);
        return Compose(eligibility, evidence, action, nowUnixMs, budgetStore, cooldownStore, WeeklyRewardActionBindingRules.MatchesWeeklyActivity);
    }

    public static WeeklyRewardAdmissionFilePreflightResult EvaluateScoreBox(ScoreBoxRewardPolicy? policy, ScoreBoxRewardEvidence? evidence, WeeklyRewardActionIdentity? action, long nowUnixMs, WeeklyRewardRoundBudgetFileStore? budgetStore, WeeklyRewardActionCooldownFileStore? cooldownStore)
    {
        var eligibility = WeeklyGrowthRewardEligibilityRules.Evaluate(policy, evidence);
        return Compose(eligibility, evidence, action, nowUnixMs, budgetStore, cooldownStore, WeeklyRewardActionBindingRules.MatchesScoreBox);
    }

    public static WeeklyRewardAdmissionFilePreflightResult EvaluateSysLevel(SysLevelRewardPolicy? policy, SysLevelRewardEvidence? evidence, WeeklyRewardActionIdentity? action, long nowUnixMs, WeeklyRewardRoundBudgetFileStore? budgetStore, WeeklyRewardActionCooldownFileStore? cooldownStore)
    {
        var eligibility = WeeklyGrowthRewardEligibilityRules.Evaluate(policy, evidence);
        return Compose(eligibility, evidence, action, nowUnixMs, budgetStore, cooldownStore, WeeklyRewardActionBindingRules.MatchesSysLevel);
    }

    public static WeeklyRewardAdmissionFilePreflightResult EvaluateRoadNode(RoadNodeRewardPolicy? policy, RoadNodeRewardEvidence? evidence, WeeklyRewardActionIdentity? action, long nowUnixMs, WeeklyRewardRoundBudgetFileStore? budgetStore, WeeklyRewardActionCooldownFileStore? cooldownStore)
    {
        var eligibility = WeeklyGrowthRewardEligibilityRules.Evaluate(policy, evidence);
        return Compose(eligibility, evidence, action, nowUnixMs, budgetStore, cooldownStore, WeeklyRewardActionBindingRules.MatchesRoadNode);
    }

    private static WeeklyRewardAdmissionFilePreflightResult Compose<T>(WeeklyRewardDecision eligibility, T? evidence, WeeklyRewardActionIdentity? action, long nowUnixMs, WeeklyRewardRoundBudgetFileStore? budgetStore, WeeklyRewardActionCooldownFileStore? cooldownStore, Func<WeeklyRewardActionIdentity?, T?, bool> matches)
        where T : class
    {
        if (evidence is not null && !matches(action, evidence))
            return new(false, "weekly-admission-action-evidence-mismatch", null, null, eligibility, null);
        if (budgetStore is null) return new(false, "weekly-round-file-store-missing", null, null, eligibility, null);
        var budgetRead = budgetStore.Read();
        if (budgetRead.Status == WeeklyRewardRoundBudgetFileStatus.Invalid)
            return new(false, budgetRead.Error ?? "weekly-round-file-invalid", null, null, eligibility, null);
        var budget = budgetRead.Status == WeeklyRewardRoundBudgetFileStatus.Missing ? WeeklyRewardRoundBudgetRules.Empty : budgetRead.State!;
        if (cooldownStore is null) return new(false, "weekly-cooldown-file-store-missing", budget, null, eligibility, null);
        var cooldownRead = cooldownStore.Read();
        if (cooldownRead.Status == WeeklyRewardActionCooldownFileStatus.Invalid)
            return new(false, cooldownRead.Error ?? "weekly-cooldown-file-invalid", budget, null, eligibility, null);
        var cooldown = cooldownRead.Status == WeeklyRewardActionCooldownFileStatus.Missing
            ? (WeeklyRewardActionIdentity.IsValid(action) ? WeeklyRewardActionCooldownRules.Empty(action!) : null)
            : cooldownRead.Cooldown;
        var admission = WeeklyRewardAdmissionRules.Evaluate(action, budget, cooldown, nowUnixMs, eligibility);
        return new(true, null, budget, cooldown, eligibility, admission);
    }
}
