using System.Collections.Immutable;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class MainTaskRewardAttemptRulesTests
{
    private static MainTaskRewardAttemptLedgerState Confirm(MainTaskRewardAttemptLedgerState state, long id) => MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(MainTaskRewardAttemptRules.Reserve(state, id).State).State, MainTaskRewardRoundOutcome.Confirmed).State;

    [Fact]
    public void Same_task_is_recorded_once_after_confirmation_or_rejection_and_ten_distinct_tasks_fill_round()
    {
        var state = MainTaskRewardAttemptLedgerState.Empty; Assert.True(MainTaskRewardAttemptRules.IsValid(state)); var r = MainTaskRewardAttemptRules.Reserve(state, 30); Assert.True(r.Accepted); Assert.Equal(30, r.State.Entries.Single().TaskId); Assert.Equal(MainTaskAttemptPhase.Pending, r.State.Entries.Single().Phase); state = r.State;
        Assert.Equal("main-task-attempt-task-already-recorded-this-round", MainTaskRewardAttemptRules.Reserve(state, 30).Reason); Assert.Equal("main-task-attempt-pending-or-unknown-blocks", MainTaskRewardAttemptRules.Reserve(state, 20).Reason);
        state = MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(state).State, MainTaskRewardRoundOutcome.Confirmed).State; Assert.Equal(MainTaskAttemptPhase.Confirmed, state.Entries.Single().Phase); Assert.Equal("main-task-attempt-task-already-recorded-this-round", MainTaskRewardAttemptRules.Reserve(state, 30).Reason);
        var rejectedEntry = MainTaskRewardAttemptRules.Reserve(state, 20).State; var rejected = MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(rejectedEntry).State, MainTaskRewardRoundOutcome.BusinessRejected).State; Assert.Equal(MainTaskAttemptPhase.BusinessRejected, rejected.Entries.Single(e => e.TaskId == 20).Phase); Assert.Equal("main-task-attempt-task-already-recorded-this-round", MainTaskRewardAttemptRules.Reserve(rejected, 20).Reason);
        state = rejected; for (long id = 1; id <= 8; id++) state = Confirm(state, id); Assert.Equal(10, state.Entries.Length); Assert.Equal("main-task-attempt-round-limit", MainTaskRewardAttemptRules.Reserve(state, 999).Reason); var rolled = MainTaskRewardAttemptRules.RollToNextRound(state); Assert.True(rolled.Accepted); Assert.Equal(MainTaskRewardAttemptLedgerState.Empty, rolled.State); Assert.True(MainTaskRewardAttemptRules.Reserve(rolled.State, 30).Accepted);
    }

    [Fact]
    public void Entries_stay_sorted_unique_and_unknown_blocks_everything_until_explicit_human_recovery_not_available_here()
    {
        var state = Confirm(MainTaskRewardAttemptLedgerState.Empty, 10); state = Confirm(state, 5); state = MainTaskRewardAttemptRules.Reserve(state, 7).State; Assert.Equal(new long[] { 5, 7, 10 }, state.Entries.Select(e => e.TaskId).ToArray()); Assert.Equal(MainTaskAttemptPhase.Pending, state.Entries[1].Phase);
        var f = MainTaskRewardAttemptRules.MarkInFlight(state); Assert.True(f.Accepted); var unknown = MainTaskRewardAttemptRules.Settle(f.State, MainTaskRewardRoundOutcome.Unknown); Assert.True(unknown.Accepted); Assert.Equal(MainTaskAttemptPhase.Unknown, unknown.State.Entries.Single(e => e.TaskId == 7).Phase);
        Assert.Equal("main-task-attempt-task-already-recorded-this-round", MainTaskRewardAttemptRules.Reserve(unknown.State, 7).Reason); Assert.Equal("main-task-attempt-pending-or-unknown-blocks", MainTaskRewardAttemptRules.Reserve(unknown.State, 8).Reason);
        foreach (var r in new[] { MainTaskRewardAttemptRules.MarkInFlight(unknown.State), MainTaskRewardAttemptRules.Settle(unknown.State, MainTaskRewardRoundOutcome.Confirmed), MainTaskRewardAttemptRules.RollToNextRound(unknown.State) }) { Assert.False(r.Accepted); Assert.Equal(unknown.State, r.State); }
        var confirm10Again = MainTaskRewardAttemptRules.Reserve(unknown.State with { Entries = unknown.State.Entries.RemoveAt(1).Add(new(70, MainTaskAttemptPhase.Confirmed)).Sort((x, y) => x.TaskId.CompareTo(y.TaskId)) }, 10); Assert.Equal("main-task-attempt-task-already-recorded-this-round", confirm10Again.Reason);
    }

    [Fact]
    public void Invalid_ledger_shapes_task_ids_or_outcomes_reject_without_mutating_valid_state()
    {
        var state = MainTaskRewardAttemptRules.Reserve(MainTaskRewardAttemptLedgerState.Empty, 10).State!; foreach (var task in new[] { 0L, -1L, long.MinValue }) { var r = MainTaskRewardAttemptRules.Reserve(MainTaskRewardAttemptLedgerState.Empty, task); Assert.Equal("main-task-attempt-task-invalid", r.Reason); Assert.Equal(MainTaskRewardAttemptLedgerState.Empty, r.State); }
        var flight = MainTaskRewardAttemptRules.MarkInFlight(state).State!; foreach (var outcome in new[] { 99, -1 }) { var r = MainTaskRewardAttemptRules.Settle(flight, (MainTaskRewardRoundOutcome)outcome); Assert.Equal("main-task-attempt-outcome-invalid", r.Reason); Assert.Equal(flight, r.State); }
        Assert.Equal("main-task-attempt-not-pending", MainTaskRewardAttemptRules.MarkInFlight(MainTaskRewardAttemptLedgerState.Empty).Reason); Assert.Equal("main-task-attempt-not-inflight", MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptLedgerState.Empty, MainTaskRewardRoundOutcome.Confirmed).Reason);
        var invalid = new MainTaskRewardAttemptLedgerState?[] { null, new(default(ImmutableArray<MainTaskAttemptEntry>)), new(ImmutableArray.Create<MainTaskAttemptEntry>((MainTaskAttemptEntry)null!)), new(ImmutableArray.Create(new MainTaskAttemptEntry(0, MainTaskAttemptPhase.Pending))), new(ImmutableArray.Create(new MainTaskAttemptEntry(5, MainTaskAttemptPhase.Pending), new MainTaskAttemptEntry(5, MainTaskAttemptPhase.Confirmed))),
            new(ImmutableArray.Create(new MainTaskAttemptEntry(5, MainTaskAttemptPhase.Pending), new MainTaskAttemptEntry(4, MainTaskAttemptPhase.Confirmed))), new(ImmutableArray.Create(new MainTaskAttemptEntry(5, (MainTaskAttemptPhase)99))), new(ImmutableArray.Create(new MainTaskAttemptEntry(5, MainTaskAttemptPhase.Pending), new MainTaskAttemptEntry(6, MainTaskAttemptPhase.Unknown))), new(Enumerable.Range(1, 11).Select(i => new MainTaskAttemptEntry(i, MainTaskAttemptPhase.Confirmed)).ToImmutableArray()) };
        foreach (var bad in invalid) { Assert.False(MainTaskRewardAttemptRules.IsValid(bad)); Assert.Equal("main-task-attempt-state-invalid", MainTaskRewardAttemptRules.Reserve(bad, 99).Reason); Assert.Equal("main-task-attempt-state-invalid", MainTaskRewardAttemptRules.RollToNextRound(bad).Reason); Assert.Equal(MainTaskRewardAttemptLedgerState.Empty, MainTaskRewardAttemptRules.RollToNextRound(bad).State); }
        Assert.Equal("main-task-attempt-round-rolled", MainTaskRewardAttemptRules.RollToNextRound(MainTaskRewardAttemptLedgerState.Empty).Reason);
        Assert.True(MainTaskRewardAttemptRules.IsValid(new MainTaskRewardAttemptLedgerState(ImmutableArray.Create(new MainTaskAttemptEntry(7, MainTaskAttemptPhase.Confirmed))))); Assert.Equal("main-task-attempt-not-inflight", MainTaskRewardAttemptRules.Settle(state, MainTaskRewardRoundOutcome.Confirmed).Reason);
    }
}
