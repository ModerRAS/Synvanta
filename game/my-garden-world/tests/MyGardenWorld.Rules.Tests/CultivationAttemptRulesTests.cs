using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Tests;

public sealed class CultivationAttemptRulesTests
{
    [Fact]
    public void Start_lifecycle_reserves_once_per_round_settles_confirmed_and_honors_three_per_day_across_explicit_rolls()
    {
        var s = CultivationAttemptRules.Empty(CultivationChainKind.Start); Assert.True(CultivationAttemptRules.IsValid(s));
        for (int day = 0; day < 3; day++)
        {
            var r = CultivationAttemptRules.Reserve(s, 701 + day); Assert.True(r.Accepted); Assert.Equal(day + 1, r.State.AttemptsToday); Assert.Equal(1, r.State.AttemptsThisRound); Assert.Equal(701 + day, r.State.PendingFlowerId); Assert.Equal(CultivationAttemptPhase.Pending, r.State.Phase);
            Assert.Equal("cultivation-attempt-not-idle-or-unresolved", CultivationAttemptRules.Reserve(r.State, 999).Reason);
            var f = CultivationAttemptRules.MarkInFlight(r.State); Assert.True(f.Accepted); Assert.Equal(CultivationAttemptPhase.InFlight, f.State.Phase);
            var c = CultivationAttemptRules.Settle(f.State, CultivationAttemptOutcome.Confirmed); Assert.True(c.Accepted); Assert.Equal(CultivationAttemptPhase.Confirmed, c.State.Phase); Assert.Null(c.State.PendingFlowerId); Assert.Equal(day + 1, c.State.AttemptsToday);
            Assert.Equal("cultivation-attempt-not-idle-or-unresolved", CultivationAttemptRules.Reserve(c.State, 999).Reason);
            var rolled = CultivationAttemptRules.RollRound(c.State); Assert.True(rolled.Accepted); Assert.Equal(CultivationAttemptPhase.Idle, rolled.State.Phase); Assert.Equal(0, rolled.State.AttemptsThisRound); Assert.Equal(day + 1, rolled.State.AttemptsToday); s = rolled.State;
        }
        Assert.Equal("cultivation-attempt-daily-limit", CultivationAttemptRules.Reserve(s, 999).Reason);
        var nextDay = CultivationAttemptRules.RollDay(s); Assert.True(nextDay.Accepted); Assert.Equal(0, nextDay.State.AttemptsToday); Assert.Equal(0, nextDay.State.AttemptsThisRound); Assert.True(CultivationAttemptRules.Reserve(nextDay.State, 999).Accepted);
    }

    [Fact]
    public void Business_rejection_consumes_round_and_unknown_blocks_all_transitions_and_both_rolls()
    {
        var start = CultivationAttemptRules.Empty(CultivationChainKind.Start); var pending = CultivationAttemptRules.Reserve(start, 801).State; var flight = CultivationAttemptRules.MarkInFlight(pending).State;
        var rejected = CultivationAttemptRules.Settle(flight, CultivationAttemptOutcome.BusinessRejected); Assert.True(rejected.Accepted); Assert.Equal(CultivationAttemptPhase.BusinessRejected, rejected.State.Phase); Assert.Equal(1, rejected.State.AttemptsThisRound); Assert.Equal(1, rejected.State.AttemptsToday); Assert.Null(rejected.State.PendingFlowerId);
        Assert.Equal("cultivation-attempt-not-idle-or-unresolved", CultivationAttemptRules.Reserve(rejected.State, 802).Reason); Assert.Equal("cultivation-attempt-not-idle-prevents-day-roll", CultivationAttemptRules.RollDay(rejected.State).Reason); Assert.True(CultivationAttemptRules.RollRound(rejected.State).Accepted);
        var unknown = CultivationAttemptRules.Settle(flight, CultivationAttemptOutcome.Unknown); Assert.True(unknown.Accepted); Assert.Equal(CultivationAttemptPhase.Unknown, unknown.State.Phase); Assert.Equal(801, unknown.State.PendingFlowerId); Assert.Equal(1, unknown.State.AttemptsToday);
        foreach (var r in new[] { CultivationAttemptRules.Reserve(unknown.State, 802), CultivationAttemptRules.MarkInFlight(unknown.State), CultivationAttemptRules.Settle(unknown.State, CultivationAttemptOutcome.Confirmed), CultivationAttemptRules.RollRound(unknown.State), CultivationAttemptRules.RollDay(unknown.State) })
        { Assert.False(r.Accepted); Assert.Equal(unknown.State, r.State); }
        Assert.Equal("cultivation-attempt-round-rolled", CultivationAttemptRules.RollRound(CultivationAttemptRules.Empty(CultivationChainKind.Start)).Reason);
    }

    [Fact]
    public void Recv_has_no_invented_daily_cap_but_obeys_round_limit_and_invalid_shapes_targets_or_outcomes_are_rejected()
    {
        var recv = CultivationAttemptRules.Empty(CultivationChainKind.Recv); var state = recv;
        for (int i = 1; i <= 5; i++) { var r = CultivationAttemptRules.Reserve(state, 900 + i); Assert.True(r.Accepted); Assert.Equal(i, r.State.AttemptsToday); var f = CultivationAttemptRules.MarkInFlight(r.State).State; Assert.True(CultivationAttemptRules.Settle(f, CultivationAttemptOutcome.Confirmed).Accepted); state = CultivationAttemptRules.RollRound(CultivationAttemptRules.Settle(f, CultivationAttemptOutcome.Confirmed).State).State; }
        Assert.True(CultivationAttemptRules.IsValid(state)); Assert.Equal("cultivation-attempt-state-invalid", CultivationAttemptRules.RollDay(CultivationAttemptRules.Empty(CultivationChainKind.Start) with { AttemptsToday = 4 }).Reason);
        var pending = CultivationAttemptRules.Reserve(recv, 901).State;
        Assert.Equal("cultivation-attempt-flower-invalid", CultivationAttemptRules.Reserve(recv, 0).Reason); Assert.Equal("cultivation-attempt-not-pending", CultivationAttemptRules.MarkInFlight(recv).Reason); Assert.Equal("cultivation-attempt-not-pending", CultivationAttemptRules.MarkInFlight(CultivationAttemptRules.MarkInFlight(pending).State).Reason); Assert.Equal("cultivation-attempt-not-inflight", CultivationAttemptRules.Settle(pending, CultivationAttemptOutcome.Confirmed).Reason);
        var flight = CultivationAttemptRules.MarkInFlight(pending).State; var invalidOutcome = CultivationAttemptRules.Settle(flight, (CultivationAttemptOutcome)99); Assert.False(invalidOutcome.Accepted); Assert.Equal("cultivation-attempt-outcome-invalid", invalidOutcome.Reason); Assert.Equal(flight, invalidOutcome.State);
        var invalid = new CultivationAttemptState?[] { null, recv with { Kind = (CultivationChainKind)99 }, recv with { AttemptsToday = -1 }, recv with { AttemptsThisRound = 2 }, recv with { AttemptsToday = 0, AttemptsThisRound = 1 }, recv with { PendingFlowerId = 1 }, pending with { PendingFlowerId = 0 }, pending with { AttemptsToday = 0 }, pending with { Phase = (CultivationAttemptPhase)99 }, flight with { PendingFlowerId = null } };
        foreach (var bad in invalid) { Assert.False(CultivationAttemptRules.IsValid(bad)); Assert.Equal("cultivation-attempt-state-invalid", CultivationAttemptRules.Reserve(bad, 1).Reason); Assert.Equal("cultivation-attempt-state-invalid", CultivationAttemptRules.RollRound(bad).Reason); }
        Assert.True(CultivationAttemptRules.IsValid(new CultivationAttemptState(CultivationChainKind.Start, 3, 1, null, CultivationAttemptPhase.Confirmed))); Assert.False(CultivationAttemptRules.IsValid(new CultivationAttemptState(CultivationChainKind.Start, 4, 1, null, CultivationAttemptPhase.Confirmed)));
    }
}
