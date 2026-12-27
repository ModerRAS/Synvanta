using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class MonthFlowerAttemptRulesTests
{
    [Fact]
    public void Empty_state_is_valid_and_one_confirmed_purchase_consumes_cycle_until_explicit_next_cycle()
    {
        var empty = MonthFlowerAttemptRules.Empty; Assert.True(MonthFlowerAttemptRules.IsValid(empty)); Assert.Equal(0, empty.AttemptsThisCycle); Assert.Null(empty.ConfirmedFlowerId);
        var reserved = MonthFlowerAttemptRules.Reserve(empty, 11); Assert.True(reserved.Accepted); Assert.Equal(1, reserved.State.AttemptsThisCycle); Assert.Equal(11, reserved.State.PendingFlowerId); Assert.Equal(MonthFlowerPendingPhase.Pending, reserved.State.PendingPhase);
        var inFlight = MonthFlowerAttemptRules.MarkInFlight(reserved.State); Assert.True(inFlight.Accepted); Assert.Equal(MonthFlowerPendingPhase.InFlight, inFlight.State.PendingPhase);
        var confirmed = MonthFlowerAttemptRules.Settle(inFlight.State, MonthFlowerAttemptOutcome.Confirmed); Assert.True(confirmed.Accepted); Assert.Equal(11, confirmed.State.ConfirmedFlowerId); Assert.Null(confirmed.State.PendingFlowerId); Assert.Equal(MonthFlowerPendingPhase.None, confirmed.State.PendingPhase); Assert.True(MonthFlowerAttemptRules.IsValid(confirmed.State));
        Assert.Equal("month-flower-attempt-cycle-limit", MonthFlowerAttemptRules.Reserve(confirmed.State, 12).Reason);
        var rolled = MonthFlowerAttemptRules.RollToNextCycle(confirmed.State); Assert.True(rolled.Accepted); Assert.Equal(MonthFlowerAttemptRules.Empty, rolled.State);
        Assert.True(MonthFlowerAttemptRules.Reserve(rolled.State, 11).Accepted);
    }

    [Fact]
    public void Business_rejection_retains_consumed_attempt_and_unknown_remains_sticky_without_roll()
    {
        var reserved = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 21).State;
        var rejected = MonthFlowerAttemptRules.Settle(MonthFlowerAttemptRules.MarkInFlight(reserved).State, MonthFlowerAttemptOutcome.BusinessRejected);
        Assert.True(rejected.Accepted); Assert.Equal(1, rejected.State.AttemptsThisCycle); Assert.Null(rejected.State.PendingFlowerId); Assert.Null(rejected.State.ConfirmedFlowerId); Assert.True(MonthFlowerAttemptRules.IsValid(rejected.State));
        Assert.Equal("month-flower-attempt-cycle-limit", MonthFlowerAttemptRules.Reserve(rejected.State, 22).Reason);
        Assert.True(MonthFlowerAttemptRules.RollToNextCycle(rejected.State).Accepted);
        var unknown = MonthFlowerAttemptRules.Settle(MonthFlowerAttemptRules.MarkInFlight(reserved).State, MonthFlowerAttemptOutcome.Unknown);
        Assert.True(unknown.Accepted); Assert.Equal(21, unknown.State.PendingFlowerId); Assert.Equal(MonthFlowerPendingPhase.Unknown, unknown.State.PendingPhase); Assert.Equal(1, unknown.State.AttemptsThisCycle);
        foreach (var action in new[] { MonthFlowerAttemptRules.Reserve(unknown.State, 22), MonthFlowerAttemptRules.MarkInFlight(unknown.State), MonthFlowerAttemptRules.Settle(unknown.State, MonthFlowerAttemptOutcome.BusinessRejected), MonthFlowerAttemptRules.Settle(unknown.State, MonthFlowerAttemptOutcome.Confirmed), MonthFlowerAttemptRules.RollToNextCycle(unknown.State) })
            Assert.False(action.Accepted);
        Assert.Equal(unknown.State, action_state(MonthFlowerAttemptRules.RollToNextCycle(unknown.State))); static MonthFlowerAttemptState action_state(MonthFlowerAttemptTransition transition) => transition.State;
    }

    [Fact]
    public void Invalid_states_targets_ordering_and_inconsistent_pending_shape_are_rejected_or_blocked()
    {
        var pending = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 31).State;
        Assert.Equal("month-flower-attempt-not-inflight", MonthFlowerAttemptRules.Settle(pending, MonthFlowerAttemptOutcome.Confirmed).Reason);
        Assert.Equal("month-flower-attempt-not-pending", MonthFlowerAttemptRules.MarkInFlight(MonthFlowerAttemptRules.MarkInFlight(pending).State).Reason);
        Assert.Equal("month-flower-attempt-pending-blocks", MonthFlowerAttemptRules.Reserve(pending, 32).Reason);
        Assert.Equal("month-flower-attempt-pending-prevents-roll", MonthFlowerAttemptRules.RollToNextCycle(pending).Reason);
        var confirmedOther = new MonthFlowerAttemptState(1, 31, null, MonthFlowerPendingPhase.None);
        Assert.Equal("month-flower-attempt-cycle-limit", MonthFlowerAttemptRules.Reserve(confirmedOther, 32).Reason); Assert.True(MonthFlowerAttemptRules.IsValid(confirmedOther));
        Assert.Equal("month-flower-attempt-flower-invalid", MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 0).Reason);
        Assert.Equal("month-flower-attempt-already-confirmed-current", MonthFlowerAttemptRules.Reserve(confirmedOther, 31).Reason);
        foreach (var bad in new MonthFlowerAttemptState?[] { null, new(-1, null, null, MonthFlowerPendingPhase.None), new(2, null, null, MonthFlowerPendingPhase.None), new(0, 31, null, MonthFlowerPendingPhase.None), new(0, 0, null, MonthFlowerPendingPhase.None), new(0, null, 1, MonthFlowerPendingPhase.None), new(0, null, 1, MonthFlowerPendingPhase.Pending), new(0, null, null, MonthFlowerPendingPhase.InFlight), new(0, null, 0, MonthFlowerPendingPhase.Unknown), new(0, 1, 1, (MonthFlowerPendingPhase)99) })
        {
            Assert.False(MonthFlowerAttemptRules.IsValid(bad)); Assert.False(MonthFlowerAttemptRules.Reserve(bad, 1).Accepted); Assert.Equal("month-flower-attempt-state-invalid", MonthFlowerAttemptRules.RollToNextCycle(bad).Reason);
        }
        Assert.Equal("month-flower-attempt-not-pending", MonthFlowerAttemptRules.MarkInFlight(MonthFlowerAttemptRules.Empty).Reason);
        Assert.Equal("month-flower-attempt-not-inflight", MonthFlowerAttemptRules.Settle(MonthFlowerAttemptRules.Empty, (MonthFlowerAttemptOutcome)99).Reason);
        var inflight = MonthFlowerAttemptRules.MarkInFlight(pending).State; var badOutcome = MonthFlowerAttemptRules.Settle(inflight, (MonthFlowerAttemptOutcome)99); Assert.False(badOutcome.Accepted); Assert.Equal("month-flower-attempt-outcome-invalid", badOutcome.Reason); Assert.Equal(inflight, badOutcome.State);
    }
}
