using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardAdmissionRulesTests
{
    private static WeeklyRewardActionIdentity A() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionCooldown Cool(long? until = null) => new(A(), until);
    private static readonly WeeklyRewardDecision Eligible = new(true, "weekly-activity-further-checks-candidate");
    private static readonly WeeklyRewardDecision NotEligible = new(false, "weekly-activity-disabled");

    [Fact]
    public void Valid_eligible_action_with_clean_budget_under_five_and_unblocked_cooldown_is_only_admissible()
    {
        var ok = WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, Eligible); Assert.True(ok.Admissible); Assert.Equal("weekly-admission-further-checks-candidate", ok.Reason);
        Assert.True(WeeklyRewardAdmissionRules.Evaluate(A(), new WeeklyRewardRoundState(4, null, WeeklyRewardRoundPhase.Ready), Cool(1000), 1000, Eligible).Admissible);
        Assert.Equal("weekly-admission-round-limit", WeeklyRewardAdmissionRules.Evaluate(A(), new WeeklyRewardRoundState(5, null, WeeklyRewardRoundPhase.Ready), Cool(), 1000, Eligible).Reason);
        foreach (var phase in new[] { WeeklyRewardRoundPhase.Pending, WeeklyRewardRoundPhase.InFlight, WeeklyRewardRoundPhase.Unknown })
            Assert.Equal("weekly-admission-pending-or-unknown-blocks", WeeklyRewardAdmissionRules.Evaluate(A(), new WeeklyRewardRoundState(1, A(), phase), Cool(), 1000, Eligible).Reason);
        Assert.Equal("weekly-admission-budget-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), null, Cool(), 1000, Eligible).Reason); Assert.Equal("weekly-admission-budget-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), new WeeklyRewardRoundState(6, null, WeeklyRewardRoundPhase.Ready), Cool(), 1000, Eligible).Reason); Assert.Equal("weekly-admission-budget-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), new WeeklyRewardRoundState(1, A(), WeeklyRewardRoundPhase.Ready), Cool(), 1000, Eligible).Reason);
    }

    [Fact]
    public void Cooldown_must_belong_to_action_and_strictly_future_block_fails_while_equal_now_is_clear()
    {
        Assert.Equal("weekly-admission-cooldown-blocked", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(1001), 1000, Eligible).Reason);
        Assert.True(WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(1000), 1000, Eligible).Admissible);
        Assert.True(WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(999), 1000, Eligible).Admissible);
        Assert.Equal("weekly-admission-cooldown-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, null, 1000, Eligible).Reason);
        Assert.Equal("weekly-admission-cooldown-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(0), 1000, Eligible).Reason);
        Assert.Equal("weekly-admission-cooldown-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, new WeeklyRewardActionCooldown(null!, null), 1000, Eligible).Reason);
        var other = new WeeklyRewardActionCooldown(A() with { WeeklyTaskId = 30260002 }, null); Assert.Equal("weekly-admission-cooldown-identity-mismatch", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, other, 1000, Eligible).Reason);
        var box = new WeeklyRewardActionCooldown(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0), null); Assert.Equal("weekly-admission-cooldown-identity-mismatch", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, box, 1000, Eligible).Reason);
        foreach (var now in new[] { 0L, -1L, long.MinValue }) Assert.Equal("weekly-admission-clock-invalid", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(), now, Eligible).Reason);
    }

    [Fact]
    public void Invalid_action_missing_or_false_eligibility_fail_closed_without_reserving_or_mutating_inputs()
    {
        Assert.Equal("weekly-admission-action-invalid", WeeklyRewardAdmissionRules.Evaluate(null, WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, Eligible).Reason);
        Assert.Equal("weekly-admission-action-invalid", WeeklyRewardAdmissionRules.Evaluate(A() with { WeeklyTaskId = 0 }, WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, Eligible).Reason); Assert.Equal("weekly-admission-action-invalid", WeeklyRewardAdmissionRules.Evaluate(A() with { GradeIndex = 2 }, WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, Eligible).Reason);
        Assert.Equal("weekly-admission-eligibility-missing", WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, null).Reason);
        var not = WeeklyRewardAdmissionRules.Evaluate(A(), WeeklyRewardRoundBudgetRules.Empty, Cool(), 1000, NotEligible); Assert.False(not.Admissible); Assert.Equal("weekly-admission-eligibility-not-eligible", not.Reason);
        var budget = WeeklyRewardRoundBudgetRules.Reserve(WeeklyRewardRoundBudgetRules.Empty, A()).State!; var before = budget.ToString(); var cooldown = Cool(); var result = WeeklyRewardAdmissionRules.Evaluate(A(), budget, cooldown, 1000, Eligible); Assert.False(result.Admissible); Assert.Equal("weekly-admission-pending-or-unknown-blocks", result.Reason); Assert.Equal(before, budget.ToString()); Assert.Null(cooldown.BlockedUntilUnixMs); Assert.NotNull(WeeklyRewardActionCooldownRules.RecordBusinessRejection(cooldown, 1000).State); Assert.Null(cooldown.BlockedUntilUnixMs);
    }
}
