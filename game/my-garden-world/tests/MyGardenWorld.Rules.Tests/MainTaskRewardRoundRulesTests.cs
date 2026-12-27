using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class MainTaskRewardRoundRulesTests
{
    [Fact]
    public void Ten_attempts_are_finite_consumed_even_on_business_rejections_and_explicit_roll_required()
    {
        Assert.Equal(10, MainTaskRewardRoundRules.DefaultMaxClaimsPerRound); Assert.True(MainTaskRewardRoundRules.IsValid(MainTaskRewardRoundRules.Empty)); var state = MainTaskRewardRoundRules.Empty;
        for (int i = 1; i <= 10; i++)
        {
            var r = MainTaskRewardRoundRules.Reserve(state, i); Assert.True(r.Accepted); Assert.Equal(i, r.State.AttemptsStarted); Assert.Equal((long)i, r.State.ActiveTaskId); Assert.Equal(MainTaskRewardRoundPhase.Pending, r.State.Phase);
            var f = MainTaskRewardRoundRules.MarkInFlight(r.State); Assert.Equal(MainTaskRewardRoundPhase.InFlight, f.State.Phase); var settled = MainTaskRewardRoundRules.Settle(f.State, i % 2 == 0 ? MainTaskRewardRoundOutcome.BusinessRejected : MainTaskRewardRoundOutcome.Confirmed); Assert.True(settled.Accepted); Assert.Equal(i, settled.State.AttemptsStarted); Assert.Null(settled.State.ActiveTaskId); Assert.Equal(MainTaskRewardRoundPhase.Ready, settled.State.Phase); state = settled.State;
        }
        Assert.Equal("main-task-round-limit", MainTaskRewardRoundRules.Reserve(state, 11).Reason); Assert.Equal("main-task-round-rolled", MainTaskRewardRoundRules.RollToNextRound(state).Reason); var rolled = MainTaskRewardRoundRules.RollToNextRound(state); Assert.Equal(MainTaskRewardRoundRules.Empty, rolled.State); Assert.True(MainTaskRewardRoundRules.Reserve(rolled.State, 11).Accepted);
    }

    [Fact]
    public void Pending_and_unknown_block_until_explicit_settlement_and_unknown_never_auto_rolls()
    {
        var pending = MainTaskRewardRoundRules.Reserve(MainTaskRewardRoundRules.Empty, 501).State!; Assert.Equal("main-task-round-pending-or-unknown-blocks", MainTaskRewardRoundRules.Reserve(pending, 502).Reason); Assert.Equal("main-task-round-unresolved-prevents-roll", MainTaskRewardRoundRules.RollToNextRound(pending).Reason);
        var flight = MainTaskRewardRoundRules.MarkInFlight(pending); Assert.True(flight.Accepted); Assert.Equal("main-task-round-not-pending", MainTaskRewardRoundRules.MarkInFlight(flight.State).Reason); Assert.Equal("main-task-round-not-inflight", MainTaskRewardRoundRules.Settle(pending, MainTaskRewardRoundOutcome.Confirmed).Reason);
        var unknown = MainTaskRewardRoundRules.Settle(flight.State, MainTaskRewardRoundOutcome.Unknown); Assert.True(unknown.Accepted); Assert.Equal(MainTaskRewardRoundPhase.Unknown, unknown.State.Phase); Assert.Equal(501L, unknown.State.ActiveTaskId); Assert.Equal(1, unknown.State.AttemptsStarted);
        foreach (var r in new[] { MainTaskRewardRoundRules.Reserve(unknown.State, 502), MainTaskRewardRoundRules.MarkInFlight(unknown.State), MainTaskRewardRoundRules.Settle(unknown.State, MainTaskRewardRoundOutcome.Confirmed), MainTaskRewardRoundRules.RollToNextRound(unknown.State) }) { Assert.False(r.Accepted); Assert.Equal(unknown.State, r.State); }
    }

    [Fact]
    public void Invalid_task_state_or_outcome_never_returns_malformed_state_or_changes_valid_state()
    {
        var pending = MainTaskRewardRoundRules.Reserve(MainTaskRewardRoundRules.Empty, 501).State!; foreach (var bad in new long[] { 0, -1, long.MinValue }) Assert.Equal("main-task-round-task-invalid", MainTaskRewardRoundRules.Reserve(pending with { Phase = MainTaskRewardRoundPhase.Ready, ActiveTaskId = null }, bad).Reason);
        var flight = MainTaskRewardRoundRules.MarkInFlight(pending).State!; foreach (var outcome in new[] { 99, -1 }) { var r = MainTaskRewardRoundRules.Settle(flight, (MainTaskRewardRoundOutcome)outcome); Assert.False(r.Accepted); Assert.Equal("main-task-round-outcome-invalid", r.Reason); Assert.Equal(flight, r.State); }
        Assert.Equal("main-task-round-not-pending", MainTaskRewardRoundRules.MarkInFlight(MainTaskRewardRoundRules.Empty).Reason); Assert.Equal("main-task-round-not-inflight", MainTaskRewardRoundRules.Settle(MainTaskRewardRoundRules.Empty, MainTaskRewardRoundOutcome.Confirmed).Reason);
        foreach (var bad in new MainTaskRewardRoundState?[] { null, MainTaskRewardRoundRules.Empty with { AttemptsStarted = -1 }, MainTaskRewardRoundRules.Empty with { AttemptsStarted = 11 }, MainTaskRewardRoundRules.Empty with { Phase = (MainTaskRewardRoundPhase)99 }, MainTaskRewardRoundRules.Empty with { ActiveTaskId = 1 }, pending with { AttemptsStarted = 0 }, pending with { ActiveTaskId = null }, pending with { ActiveTaskId = 0 }, pending with { Phase = (MainTaskRewardRoundPhase)99 }, new(11, 1, MainTaskRewardRoundPhase.InFlight) })
        { Assert.False(MainTaskRewardRoundRules.IsValid(bad)); Assert.Equal("main-task-round-state-invalid", MainTaskRewardRoundRules.Reserve(bad, 501).Reason); var rolled = MainTaskRewardRoundRules.RollToNextRound(bad); Assert.False(rolled.Accepted); Assert.Equal(MainTaskRewardRoundRules.Empty, rolled.State); }
        Assert.True(MainTaskRewardRoundRules.IsValid(new MainTaskRewardRoundState(10, null, MainTaskRewardRoundPhase.Ready))); Assert.True(MainTaskRewardRoundRules.IsValid(new MainTaskRewardRoundState(10, 1, MainTaskRewardRoundPhase.Unknown)));
    }
}
