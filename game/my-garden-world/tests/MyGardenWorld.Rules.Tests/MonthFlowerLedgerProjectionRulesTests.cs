using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class MonthFlowerLedgerProjectionRulesTests
{
    [Fact]
    public void Invalid_states_or_missing_nonpositive_candidate_map_to_unknown()
    {
        var pending = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 31).State;
        foreach (var candidate in new long?[] { null, 0, -1 }) { Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(MonthFlowerAttemptRules.Empty, candidate)); Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(pending, candidate)); }
        foreach (var state in new MonthFlowerAttemptState?[] { null, new(-1, null, null, MonthFlowerPendingPhase.None), new(0, 0, null, MonthFlowerPendingPhase.None), new(0, null, null, MonthFlowerPendingPhase.Pending), new(0, null, 31, MonthFlowerPendingPhase.Pending), new(0, null, 31, (MonthFlowerPendingPhase)99), new MonthFlowerAttemptState(2, null, 31, MonthFlowerPendingPhase.InFlight) })
            Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(state, 31));
    }

    [Fact]
    public void Clean_rejected_and_confirmed_same_or_other_project_deterministically()
    {
        Assert.Equal(MonthFlowerLedgerStatus.Clean, MonthFlowerLedgerProjectionRules.Project(MonthFlowerAttemptRules.Empty, 31));
        var reserved = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 31).State; var flight = MonthFlowerAttemptRules.MarkInFlight(reserved).State;
        var rejected = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.BusinessRejected).State; Assert.Equal(MonthFlowerLedgerStatus.Rejected, MonthFlowerLedgerProjectionRules.Project(rejected, 31));
        Assert.Equal(MonthFlowerLedgerStatus.Rejected, MonthFlowerLedgerProjectionRules.Project(rejected, 32));
        var confirmed = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Confirmed).State;
        Assert.Equal(MonthFlowerLedgerStatus.ConfirmedCurrentFlower, MonthFlowerLedgerProjectionRules.Project(confirmed, 31));
        Assert.Equal(MonthFlowerLedgerStatus.ConfirmedOtherFlower, MonthFlowerLedgerProjectionRules.Project(confirmed, 32));
        foreach (var candidate in new long?[] { null, 0, -1 })
        { Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(confirmed, candidate)); Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(rejected, candidate)); }
        Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(MonthFlowerAttemptRules.Empty with { AttemptsThisCycle = 2 }, 31));
        Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerLedgerProjectionRules.Project(confirmed with { AttemptsThisCycle = 2 }, 31));
        Assert.Equal(MonthFlowerLedgerStatus.Rejected, MonthFlowerLedgerProjectionRules.Project(MonthFlowerAttemptRules.Empty with { AttemptsThisCycle = 1 }, 31));
    }

    [Fact]
    public void Pending_inflight_and_delivery_unknown_are_not_collapsed_into_rejected_or_clean()
    {
        var reserved = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 41).State;
        Assert.Equal(MonthFlowerLedgerStatus.Pending, MonthFlowerLedgerProjectionRules.Project(reserved, 41)); Assert.Equal(MonthFlowerLedgerStatus.Pending, MonthFlowerLedgerProjectionRules.Project(reserved, 42));
        var flight = MonthFlowerAttemptRules.MarkInFlight(reserved).State; Assert.Equal(MonthFlowerLedgerStatus.InFlight, MonthFlowerLedgerProjectionRules.Project(flight, 41));
        var unknown = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Unknown).State; Assert.Equal(MonthFlowerLedgerStatus.DeliveryUnknown, MonthFlowerLedgerProjectionRules.Project(unknown, 41)); Assert.Equal(MonthFlowerLedgerStatus.DeliveryUnknown, MonthFlowerLedgerProjectionRules.Project(unknown, 42));
        Assert.NotEqual(MonthFlowerLedgerStatus.Rejected, MonthFlowerLedgerProjectionRules.Project(unknown, 41)); Assert.NotEqual(MonthFlowerLedgerStatus.Clean, MonthFlowerLedgerProjectionRules.Project(flight, 41));
        var blockedByPending = MonthFlowerPurchaseEligibilityRules.Evaluate(new MonthFlowerPurchasePolicy(true), new(true, 41, 100, VipFactState.Yes, VipFactState.Yes, 0, VipFactState.Yes, 500, 0, MonthFlowerLedgerProjectionRules.Project(flight, 41)));
        Assert.False(blockedByPending.Eligible); Assert.Equal("month-flower-ledger-not-clean-or-confirmed-other", blockedByPending.Reason);
    }
}
