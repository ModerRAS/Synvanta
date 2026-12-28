using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteAttemptRulesTests
{
    private static CyclicNoteAttemptKey K(long task = 11, string period = "day-1", long batch = 99) => new(batch, period, task);
    private static CyclicNoteAttemptLedger Empty => CyclicNoteAttemptLedger.Empty;
    private static CyclicNoteAttemptTransition Reserve(long id = 1, CyclicNoteAttemptKey? key = null) => CyclicNoteAttemptRules.Reserve(Empty, id, key ?? K());
    private static CyclicNoteAttemptLedger InFlight() => CyclicNoteAttemptRules.MarkInFlight(Reserve().State, 1).State;
    private static CyclicNoteAttemptLedger Settled(CyclicNoteAttemptOutcome outcome) => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 1, outcome).State;

    [Fact]
    public void Empty_and_reservation_validate_positive_key_batch_period_task_unique_pending_and_global_serial_block()
    {
        Assert.True(CyclicNoteAttemptRules.IsValid(Empty)); Assert.Empty(Empty.Entries); var one = Reserve(); Assert.True(one.Accepted); Assert.Equal("cyclic-note-attempt-reserved-in-memory", one.Reason); var entry = Assert.Single(one.State.Entries); Assert.Equal(1, entry.AttemptId); Assert.Equal(CyclicNoteAttemptPhase.Pending, entry.Phase); Assert.Equal(K(), entry.Key); Assert.True(CyclicNoteAttemptRules.IsValid(one.State));
        Assert.Equal("cyclic-note-attempt-id-already-recorded", CyclicNoteAttemptRules.Reserve(one.State, 1, K(task: 22)).Reason); Assert.Equal("cyclic-note-attempt-target-already-recorded", CyclicNoteAttemptRules.Reserve(one.State, 2, K()).Reason); var other = CyclicNoteAttemptRules.Reserve(one.State, 2, K(task: 22)); Assert.False(other.Accepted); Assert.Equal("cyclic-note-attempt-unresolved-blocks", other.Reason); Assert.Equal(one.State, other.State);
        Assert.Equal("cyclic-note-attempt-id-invalid", Reserve(0).Reason); Assert.Equal("cyclic-note-attempt-id-invalid", Reserve(-1).Reason);
        foreach (var key in new CyclicNoteAttemptKey?[] { null, K(batch: 0), K(batch: -1), K(task: 0), K(task: -1), K(period: ""), K(period: "\t"), K(period: null!) }) { var bad = CyclicNoteAttemptRules.Reserve(Empty, 1, key); Assert.False(bad.Accepted); Assert.Equal("cyclic-note-attempt-key-invalid", bad.Reason); Assert.Empty(bad.State.Entries); }
        Assert.True(Reserve(1, K(task: long.MaxValue, period: " day ")).Accepted); Assert.NotEqual(K(), K(period: "Day-1")); Assert.NotEqual(K(), K(batch: 100)); Assert.NotEqual(K(), K(task: 22)); Assert.NotEqual(K(task: 1), K(task: 2));
    }

    [Fact]
    public void Explicit_phase_lifecycle_sticky_keys_unknown_resolution_and_no_automatic_retry_or_period_roll()
    {
        var pending = Reserve().State; var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, 1); Assert.True(inFlight.Accepted); Assert.Equal("cyclic-note-attempt-inflight", inFlight.Reason); Assert.Equal("cyclic-note-attempt-not-found", CyclicNoteAttemptRules.MarkInFlight(pending, 2).Reason); Assert.Equal("cyclic-note-attempt-id-invalid", CyclicNoteAttemptRules.MarkInFlight(pending, 0).Reason); Assert.Equal("cyclic-note-attempt-not-inflight", CyclicNoteAttemptRules.SettleInFlight(pending, 1, CyclicNoteAttemptOutcome.Confirmed).Reason);
        Assert.Equal("cyclic-note-attempt-outcome-invalid", CyclicNoteAttemptRules.SettleInFlight(inFlight.State, 1, (CyclicNoteAttemptOutcome)99).Reason); Assert.Equal("cyclic-note-attempt-not-found", CyclicNoteAttemptRules.SettleInFlight(inFlight.State, 2, CyclicNoteAttemptOutcome.Confirmed).Reason);
        var confirmed = CyclicNoteAttemptRules.SettleInFlight(inFlight.State, 1, CyclicNoteAttemptOutcome.Confirmed); Assert.True(confirmed.Accepted); Assert.Equal("cyclic-note-attempt-confirmed", confirmed.Reason); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, confirmed.State.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-not-pending", CyclicNoteAttemptRules.MarkInFlight(confirmed.State, 1).Reason); Assert.Equal("cyclic-note-attempt-target-already-recorded", CyclicNoteAttemptRules.Reserve(confirmed.State, 2, K()).Reason);
        var next = CyclicNoteAttemptRules.Reserve(confirmed.State, 2, K(task: 22)); Assert.True(next.Accepted); Assert.Equal(new long[] { 1, 2 }, next.State.Entries.Select(e => e.AttemptId)); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, next.State.Entries[0].Phase); Assert.Equal(CyclicNoteAttemptPhase.Pending, next.State.Entries[1].Phase); Assert.Equal("cyclic-note-attempt-unresolved-blocks", CyclicNoteAttemptRules.Reserve(next.State, 3, K(task: 33)).Reason);
        var rejected = Settled(CyclicNoteAttemptOutcome.BusinessRejected); Assert.Equal(CyclicNoteAttemptPhase.BusinessRejected, rejected.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-target-already-recorded", CyclicNoteAttemptRules.Reserve(rejected, 2, K()).Reason); Assert.True(CyclicNoteAttemptRules.Reserve(rejected, 2, K(task: 22)).Accepted); Assert.True(CyclicNoteAttemptRules.Reserve(rejected, 2, K(period: "day-2")).Accepted);
        var unknown = Settled(CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptPhase.Unknown, unknown.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-unresolved-blocks", CyclicNoteAttemptRules.Reserve(unknown, 2, K(task: 22)).Reason); Assert.Equal("cyclic-note-attempt-not-unknown", CyclicNoteAttemptRules.ResolveUnknown(inFlight.State, 1, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-note-attempt-not-unknown", CyclicNoteAttemptRules.ResolveUnknown(confirmed.State, 1, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-note-attempt-outcome-invalid", CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.Unknown).Reason); Assert.Equal("cyclic-note-attempt-outcome-invalid", CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, (CyclicNoteAttemptOutcome)0).Reason); Assert.Equal("cyclic-note-attempt-not-found", CyclicNoteAttemptRules.ResolveUnknown(unknown, 2, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-note-attempt-id-invalid", CyclicNoteAttemptRules.ResolveUnknown(unknown, -1, CyclicNoteAttemptOutcome.Confirmed).Reason);
        var resolvedConfirmed = CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal("cyclic-note-attempt-unknown-resolved-confirmed", resolvedConfirmed.Reason); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, resolvedConfirmed.State.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-not-unknown", CyclicNoteAttemptRules.ResolveUnknown(resolvedConfirmed.State, 1, CyclicNoteAttemptOutcome.BusinessRejected).Reason);
        var resolvedRejected = CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.BusinessRejected); Assert.Equal("cyclic-note-attempt-unknown-resolved-business-rejected", resolvedRejected.Reason); Assert.Equal(CyclicNoteAttemptPhase.BusinessRejected, resolvedRejected.State.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-target-already-recorded", CyclicNoteAttemptRules.Reserve(resolvedRejected.State, 2, K()).Reason); Assert.True(CyclicNoteAttemptRules.Reserve(resolvedRejected.State, 2, K(task: 22)).Accepted); Assert.Equal(CyclicNoteAttemptPhase.Unknown, unknown.Entries.Single().Phase);
    }

    [Fact]
    public void Invalid_ledger_shapes_fail_closed_and_value_equality_hash_and_immutability_hold()
    {
        var pending = Reserve().State; var first = new CyclicNoteAttemptEntry(1, K(), CyclicNoteAttemptPhase.Confirmed); var second = new CyclicNoteAttemptEntry(2, K(task: 22), CyclicNoteAttemptPhase.Pending);
        foreach (var bad in new CyclicNoteAttemptLedger?[] { null, new(default), new(ImmutableArray.Create(second, first)), new(ImmutableArray.Create(first, first)), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(0, K(), CyclicNoteAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(), (CyclicNoteAttemptPhase)99))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, null!, CyclicNoteAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(period: " "), CyclicNoteAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(), CyclicNoteAttemptPhase.Confirmed), new CyclicNoteAttemptEntry(2, K(), CyclicNoteAttemptPhase.BusinessRejected))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(), CyclicNoteAttemptPhase.Pending), new CyclicNoteAttemptEntry(2, K(task: 22), CyclicNoteAttemptPhase.Unknown))), new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(), CyclicNoteAttemptPhase.InFlight), new CyclicNoteAttemptEntry(2, K(task: 22), CyclicNoteAttemptPhase.Pending))) })
        {
            Assert.False(CyclicNoteAttemptRules.IsValid(bad));
            foreach (var r in new[] { CyclicNoteAttemptRules.Reserve(bad, 3, K(task: 33)), CyclicNoteAttemptRules.MarkInFlight(bad, 1), CyclicNoteAttemptRules.SettleInFlight(bad, 1, CyclicNoteAttemptOutcome.Confirmed), CyclicNoteAttemptRules.ResolveUnknown(bad, 1, CyclicNoteAttemptOutcome.Confirmed) }) { Assert.False(r.Accepted); Assert.Equal("cyclic-note-attempt-state-invalid", r.Reason); Assert.Empty(r.State.Entries); }
        }
        Assert.Equal(pending, Reserve().State); Assert.Equal(pending.GetHashCode(), Reserve().State.GetHashCode()); Assert.Equal(first, first with { Key = new CyclicNoteAttemptKey(99, string.Concat("day", "-1"), 11) }); Assert.NotEqual(first, first with { Phase = CyclicNoteAttemptPhase.Unknown });
        var same = pending.Entries.Select(e => new CyclicNoteAttemptEntry(e.AttemptId, new CyclicNoteAttemptKey(e.Key.BatchId, new string(e.Key.PeriodKey.AsSpan()), e.Key.TaskId), e.Phase)).ToImmutableArray(); var copy = pending with { Entries = same }; Assert.Equal(pending, copy); Assert.Equal(pending.GetHashCode(), copy.GetHashCode()); Assert.NotEqual(pending, pending with { Entries = ImmutableArray.Create(pending.Entries[0] with { Phase = CyclicNoteAttemptPhase.Unknown }) });
        Assert.Equal(CyclicNoteAttemptRules.MarkInFlight(pending, 1).State, CyclicNoteAttemptRules.MarkInFlight(copy, 1).State); Assert.Equal(CyclicNoteAttemptRules.MarkInFlight(pending, 1).State.GetHashCode(), CyclicNoteAttemptRules.MarkInFlight(copy, 1).State.GetHashCode());
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = CyclicNoteAttemptRules.Reserve(Empty, 5, K());
        Assert.True(first.Accepted);
        var smaller = CyclicNoteAttemptRules.Reserve(first.State, 2, K(task: 22));
        Assert.False(smaller.Accepted); Assert.Equal("cyclic-note-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        var settled = CyclicNoteAttemptRules.SettleInFlight(CyclicNoteAttemptRules.MarkInFlight(first.State, 5).State, 5, CyclicNoteAttemptOutcome.Confirmed).State;
        Assert.True(CyclicNoteAttemptRules.Reserve(settled, 6, K(task: 22)).Accepted);
    }
}
