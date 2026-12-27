using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardRoundBudgetRulesTests
{
    private static WeeklyRewardActionIdentity A(int task = 1) => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: task, BusinessWeekKey: "w");
    private static WeeklyRewardActionIdentity B(int index = 0) => new(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: index);
    private static WeeklyRewardActionIdentity C(long level = 1) => new(WeeklyRewardActionKind.SysLevel, "account-A", Classify: 1, Level: level);
    private static WeeklyRewardActionIdentity D(long id = 1) => new(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: id);

    [Fact]
    public void Five_started_claims_are_counted_even_after_rejections_and_explicit_new_round_is_required()
    {
        Assert.True(WeeklyRewardRoundBudgetRules.IsValid(WeeklyRewardRoundBudgetRules.Empty)); var state = WeeklyRewardRoundBudgetRules.Empty;
        var actions = new[] { A(), B(), C(), D(), A(2) };
        for (int i = 0; i < actions.Length; i++)
        {
            var reserve = WeeklyRewardRoundBudgetRules.Reserve(state, actions[i]); Assert.True(reserve.Accepted); Assert.Equal(i + 1, reserve.State.AttemptsStarted); Assert.Equal(actions[i], reserve.State.ActiveAction); Assert.Equal(WeeklyRewardRoundPhase.Pending, reserve.State.Phase);
            var flight = WeeklyRewardRoundBudgetRules.MarkInFlight(reserve.State); Assert.True(flight.Accepted); Assert.Equal(WeeklyRewardRoundPhase.InFlight, flight.State.Phase);
            var outcome = i % 2 == 0 ? WeeklyRewardRoundOutcome.Confirmed : WeeklyRewardRoundOutcome.BusinessRejected; var settled = WeeklyRewardRoundBudgetRules.Settle(flight.State, outcome); Assert.True(settled.Accepted); Assert.Equal(i + 1, settled.State.AttemptsStarted); Assert.Null(settled.State.ActiveAction); Assert.Equal(WeeklyRewardRoundPhase.Ready, settled.State.Phase); state = settled.State;
        }
        Assert.Equal("weekly-round-limit", WeeklyRewardRoundBudgetRules.Reserve(state, A(3)).Reason); var rolled = WeeklyRewardRoundBudgetRules.RollToNextRound(state); Assert.True(rolled.Accepted); Assert.Equal(WeeklyRewardRoundBudgetRules.Empty, rolled.State); Assert.True(WeeklyRewardRoundBudgetRules.Reserve(rolled.State, A()).Accepted);
    }

    [Fact]
    public void Pending_inflight_and_unknown_block_further_reservations_and_unknown_blocks_roll_until_not_auto_retried()
    {
        var r = WeeklyRewardRoundBudgetRules.Reserve(WeeklyRewardRoundBudgetRules.Empty, A()); Assert.True(r.Accepted);
        Assert.Equal("weekly-round-pending-or-unknown-blocks", WeeklyRewardRoundBudgetRules.Reserve(r.State, B()).Reason); Assert.Equal("weekly-round-unresolved-prevents-roll", WeeklyRewardRoundBudgetRules.RollToNextRound(r.State).Reason);
        var f = WeeklyRewardRoundBudgetRules.MarkInFlight(r.State); Assert.True(f.Accepted); Assert.Equal("weekly-round-not-pending", WeeklyRewardRoundBudgetRules.MarkInFlight(f.State).Reason); Assert.Equal("weekly-round-not-inflight", WeeklyRewardRoundBudgetRules.Settle(r.State, WeeklyRewardRoundOutcome.Confirmed).Reason);
        var u = WeeklyRewardRoundBudgetRules.Settle(f.State, WeeklyRewardRoundOutcome.Unknown); Assert.True(u.Accepted); Assert.Equal(WeeklyRewardRoundPhase.Unknown, u.State.Phase); Assert.Equal(1, u.State.AttemptsStarted); Assert.Equal(A(), u.State.ActiveAction);
        foreach (var rejected in new[] { WeeklyRewardRoundBudgetRules.Reserve(u.State, B()), WeeklyRewardRoundBudgetRules.MarkInFlight(u.State), WeeklyRewardRoundBudgetRules.Settle(u.State, WeeklyRewardRoundOutcome.Confirmed), WeeklyRewardRoundBudgetRules.RollToNextRound(u.State) }) { Assert.False(rejected.Accepted); Assert.Equal(u.State, rejected.State); }
        var badOutcome = WeeklyRewardRoundBudgetRules.Settle(f.State, (WeeklyRewardRoundOutcome)99); Assert.False(badOutcome.Accepted); Assert.Equal("weekly-round-outcome-invalid", badOutcome.Reason); Assert.Equal(f.State, badOutcome.State);
    }

    [Fact]
    public void Invalid_action_states_structure_counts_and_bad_outcomes_are_rejected_without_spending_budget()
    {
        var idle = WeeklyRewardRoundBudgetRules.Empty; Assert.Equal("weekly-round-action-invalid", WeeklyRewardRoundBudgetRules.Reserve(idle, null).Reason); Assert.Equal("weekly-round-action-invalid", WeeklyRewardRoundBudgetRules.Reserve(idle, A() with { WeeklyTaskId = 0 }).Reason); Assert.Equal(idle, WeeklyRewardRoundBudgetRules.Reserve(idle, null).State);
        Assert.Equal("weekly-round-not-pending", WeeklyRewardRoundBudgetRules.MarkInFlight(idle).Reason); Assert.Equal("weekly-round-not-inflight", WeeklyRewardRoundBudgetRules.Settle(idle, WeeklyRewardRoundOutcome.Confirmed).Reason); Assert.Equal("weekly-round-rolled", WeeklyRewardRoundBudgetRules.RollToNextRound(idle).Reason);
        var pending = WeeklyRewardRoundBudgetRules.Reserve(idle, A()).State!; Assert.Equal("weekly-round-not-pending", WeeklyRewardRoundBudgetRules.MarkInFlight(WeeklyRewardRoundBudgetRules.MarkInFlight(pending).State).Reason); Assert.Equal("weekly-round-not-inflight", WeeklyRewardRoundBudgetRules.Settle(pending, WeeklyRewardRoundOutcome.Confirmed).Reason);
        foreach (var bad in new WeeklyRewardRoundState?[] { null, idle with { AttemptsStarted = -1 }, idle with { AttemptsStarted = 6 }, idle with { Phase = (WeeklyRewardRoundPhase)99 }, idle with { ActiveAction = A() }, pending with { AttemptsStarted = 0 }, pending with { ActiveAction = null }, pending with { ActiveAction = A() with { WeeklyTaskId = 0 } }, pending with { Phase = (WeeklyRewardRoundPhase)99 }, new WeeklyRewardRoundState(6, A(), WeeklyRewardRoundPhase.Unknown) })
        { Assert.False(WeeklyRewardRoundBudgetRules.IsValid(bad)); Assert.Equal("weekly-round-state-invalid", WeeklyRewardRoundBudgetRules.Reserve(bad, B()).Reason); Assert.Equal("weekly-round-state-invalid", WeeklyRewardRoundBudgetRules.RollToNextRound(bad).Reason); Assert.Equal(idle, WeeklyRewardRoundBudgetRules.RollToNextRound(bad).State); }
        var maxReady = new WeeklyRewardRoundState(5, null, WeeklyRewardRoundPhase.Ready); Assert.True(WeeklyRewardRoundBudgetRules.IsValid(maxReady)); Assert.Equal("weekly-round-limit", WeeklyRewardRoundBudgetRules.Reserve(maxReady, A()).Reason); Assert.Equal("weekly-round-rolled", WeeklyRewardRoundBudgetRules.RollToNextRound(maxReady).Reason);
    }
}
