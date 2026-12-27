namespace MyGardenWorld.Rules.WeeklyRewards;

public sealed record WeeklyRewardAdmissionDecision(bool Admissible, string Reason);

/// <summary>
/// Pure final pre-reservation check combining explicit arrival-reward eligibility with the matching action's
/// cooldown and round budget. It reserves nothing, dispatches nothing and does not verify receipt provenance.
/// </summary>
public static class WeeklyRewardAdmissionRules
{
    public static WeeklyRewardAdmissionDecision Evaluate(
        WeeklyRewardActionIdentity? action,
        WeeklyRewardRoundState? budget,
        WeeklyRewardActionCooldown? cooldown,
        long nowUnixMs,
        WeeklyRewardDecision? eligibility)
    {
        if (!WeeklyRewardActionIdentity.IsValid(action)) return No("weekly-admission-action-invalid");
        if (!WeeklyRewardActionCooldownRules.IsValid(cooldown)) return No("weekly-admission-cooldown-invalid");
        if (cooldown!.Identity != action) return No("weekly-admission-cooldown-identity-mismatch");
        if (!WeeklyRewardRoundBudgetRules.IsValid(budget)) return No("weekly-admission-budget-invalid");
        if (nowUnixMs <= 0) return No("weekly-admission-clock-invalid");
        if (WeeklyRewardActionCooldownRules.IsBlocked(cooldown, nowUnixMs)) return No("weekly-admission-cooldown-blocked");
        if (budget!.Phase != WeeklyRewardRoundPhase.Ready || budget.ActiveAction is not null) return No("weekly-admission-pending-or-unknown-blocks");
        if (budget.AttemptsStarted >= WeeklyRewardActionCooldownRules.MaxClaimsPerRound) return No("weekly-admission-round-limit");
        if (eligibility is null) return No("weekly-admission-eligibility-missing");
        if (!eligibility.Eligible) return No("weekly-admission-eligibility-not-eligible");
        return new(true, "weekly-admission-further-checks-candidate");
    }

    private static WeeklyRewardAdmissionDecision No(string reason) => new(false, reason);
}
