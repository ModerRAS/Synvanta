using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicStoryAttemptRulesTests
{
    private static CyclicStoryAttemptKey K(long order = 0, string period = "day-1", long batch = 99) => new(batch, period, order);
    private static CyclicStoryAttemptLedger Empty => CyclicStoryAttemptLedger.Empty;
    private static CyclicStoryAttemptTransition Reserve(long id = 1, CyclicStoryAttemptKey? key = null) => CyclicStoryAttemptRules.Reserve(Empty, id, key ?? K());
    private static CyclicStoryAttemptLedger InFlight() => CyclicStoryAttemptRules.MarkInFlight(Reserve().State, 1).State;
    private static CyclicStoryAttemptLedger Settled(CyclicStoryAttemptOutcome outcome) => CyclicStoryAttemptRules.SettleInFlight(InFlight(), 1, outcome).State;

    [Fact]
    public void Empty_reservation_is_only_pending_scoped_by_batch_period_order_and_rejects_bad_ids_keys_or_parallel_work()
    {
        Assert.True(CyclicStoryAttemptRules.IsValid(Empty)); Assert.Empty(Empty.Entries);
        var one = Reserve(); Assert.True(one.Accepted); Assert.Equal("cyclic-story-attempt-reserved-in-memory", one.Reason); var entry = Assert.Single(one.State.Entries); Assert.Equal(1, entry.AttemptId); Assert.Equal(CyclicStoryAttemptPhase.Pending, entry.Phase); Assert.Equal(K(), entry.Key); Assert.True(CyclicStoryAttemptRules.IsValid(one.State));
        Assert.Equal("cyclic-story-attempt-id-already-recorded", CyclicStoryAttemptRules.Reserve(one.State, 1, K(order: 1)).Reason);
        Assert.Equal("cyclic-story-attempt-target-already-recorded", CyclicStoryAttemptRules.Reserve(one.State, 2, K()).Reason);
        var other = CyclicStoryAttemptRules.Reserve(one.State, 2, K(order: 1)); Assert.False(other.Accepted); Assert.Equal("cyclic-story-attempt-unresolved-blocks", other.Reason); Assert.Equal(one.State, other.State);
        Assert.Equal("cyclic-story-attempt-id-invalid", ReservedBad(0, K()).Reason); Assert.Equal("cyclic-story-attempt-id-invalid", ReservedBad(-1, K()).Reason);
        foreach (var key in new CyclicStoryAttemptKey?[] { null, K(batch: 0), K(batch: -1), K(order: -1), K(period: ""), K(period: "  "), K(period: null!) }) { var bad = ReservedBad(1, key); Assert.False(bad.Accepted); Assert.Equal("cyclic-story-attempt-key-invalid", bad.Reason); Assert.Empty(bad.State.Entries); }
        Assert.True(ReservedBad(1, K(order: long.MaxValue, period: " day-1 ")).Accepted); Assert.NotEqual(K(), K(period: "Day-1")); Assert.NotEqual(K(), K(batch: 100)); Assert.NotEqual(K(), K(order: 1)); Assert.NotEqual(K(), K(period: "day-2"));
    }

    [Fact]
    public void Strict_phase_order_explicit_unknown_resolution_and_no_retry_even_after_terminal_outcomes_or_new_local_period()
    {
        var pending = Reserve().State; var inFlight = CyclicStoryAttemptRules.MarkInFlight(pending, 1); Assert.True(inFlight.Accepted); Assert.Equal("cyclic-story-attempt-inflight", inFlight.Reason);
        Assert.Equal("cyclic-story-attempt-not-found", CyclicStoryAttemptRules.MarkInFlight(pending, 2).Reason); Assert.Equal("cyclic-story-attempt-id-invalid", CyclicStoryAttemptRules.MarkInFlight(pending, 0).Reason); Assert.Equal("cyclic-story-attempt-not-inflight", CyclicStoryAttemptRules.SettleInFlight(pending, 1, CyclicStoryAttemptOutcome.Confirmed).Reason);
        Assert.Equal("cyclic-story-attempt-outcome-invalid", CyclicStoryAttemptRules.SettleInFlight(inFlight.State, 1, (CyclicStoryAttemptOutcome)99).Reason); Assert.Equal("cyclic-story-attempt-not-found", CyclicStoryAttemptRules.SettleInFlight(inFlight.State, 2, CyclicStoryAttemptOutcome.Confirmed).Reason);
        var confirmed = CyclicStoryAttemptRules.SettleInFlight(inFlight.State, 1, CyclicStoryAttemptOutcome.Confirmed); Assert.True(confirmed.Accepted); Assert.Equal("cyclic-story-attempt-confirmed", confirmed.Reason); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, confirmed.State.Entries.Single().Phase);
        Assert.Equal("cyclic-story-attempt-target-already-recorded", CyclicStoryAttemptRules.Reserve(confirmed.State, 2, K()).Reason); Assert.Equal("cyclic-story-attempt-not-pending", CyclicStoryAttemptRules.MarkInFlight(confirmed.State, 1).Reason);
        var next = CyclicStoryAttemptRules.Reserve(confirmed.State, 2, K(order: 1)); Assert.True(next.Accepted); Assert.Equal(new long[] { 1, 2 }, next.State.Entries.Select(e => e.AttemptId)); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, next.State.Entries[0].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, next.State.Entries[1].Phase);
        Assert.Equal("cyclic-story-attempt-unresolved-blocks", CyclicStoryAttemptRules.Reserve(next.State, 3, K(order: 2)).Reason);
        var rejected = SpecialOutcome(CyclicStoryAttemptOutcome.BusinessRejected); Assert.Equal("cyclic-story-attempt-business-rejected", rejected.Reason); Assert.Equal(CyclicStoryAttemptPhase.BusinessRejected, rejected.State.Entries.Single().Phase); Assert.Equal("cyclic-story-attempt-target-already-recorded", CyclicStoryAttemptRules.Reserve(rejected.State, 2, K()).Reason); Assert.True(CyclicStoryAttemptRules.Reserve(rejected.State, 2, K(order: 1)).Accepted); Assert.True(CyclicStoryAttemptRules.Reserve(rejected.State, 2, K(period: "day-2")).Accepted);
        var unknown = SpecialOutcome(CyclicStoryAttemptOutcome.Unknown); Assert.Equal("cyclic-story-attempt-unknown", unknown.Reason); Assert.Equal("cyclic-story-attempt-unresolved-blocks", CyclicStoryAttemptRules.Reserve(unknown.State, 2, K(order: 1)).Reason);
        Assert.Equal("cyclic-story-attempt-not-unknown", CyclicStoryAttemptRules.ResolveUnknown(inFlight.State, 1, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-story-attempt-not-unknown", CyclicStoryAttemptRules.ResolveUnknown(confirmed.State, 1, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-story-attempt-outcome-invalid", CyclicStoryAttemptRules.ResolveUnknown(unknown.State, 1, CyclicStoryAttemptOutcome.Unknown).Reason); Assert.Equal("cyclic-story-attempt-outcome-invalid", CyclicStoryAttemptRules.ResolveUnknown(unknown.State, 1, (CyclicStoryAttemptOutcome)0).Reason); Assert.Equal("cyclic-story-attempt-not-found", CyclicStoryAttemptRules.ResolveUnknown(unknown.State, 2, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-story-attempt-id-invalid", CyclicStoryAttemptRules.ResolveUnknown(unknown.State, -1, CyclicStoryAttemptOutcome.Confirmed).Reason);
        var resolvedConfirmed = CyclicStoryAttemptRules.ResolveUnknown(unknown.State, 1, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal("cyclic-story-attempt-unknown-resolved-confirmed", resolvedConfirmed.Reason); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, resolvedConfirmed.State.Entries.Single().Phase); Assert.Equal("cyclic-story-attempt-not-unknown", CyclicStoryAttemptRules.ResolveUnknown(resolvedConfirmed.State, 1, CyclicStoryAttemptOutcome.BusinessRejected).Reason);
        var resolvedRejected = CyclicStoryAttemptRules.ResolveUnknown(unknown.State, 1, CyclicStoryAttemptOutcome.BusinessRejected); Assert.Equal("cyclic-story-attempt-unknown-resolved-business-rejected", resolvedRejected.Reason); Assert.Equal(CyclicStoryAttemptPhase.BusinessRejected, resolvedRejected.State.Entries.Single().Phase); Assert.Equal("cyclic-story-attempt-target-already-recorded", CyclicStoryAttemptRules.Reserve(resolvedRejected.State, 2, K()).Reason); Assert.True(CyclicStoryAttemptRules.Reserve(resolvedRejected.State, 2, K(order: 1)).Accepted); Assert.Equal(CyclicStoryAttemptPhase.Unknown, unknown.State.Entries.Single().Phase);
    }

    [Fact]
    public void Invalid_states_fail_closed_without_partial_mutation_and_content_equality_hash_and_immutability_hold()
    {
        var pending = Reserve().State; var first = new CyclicStoryAttemptEntry(1, K(), CyclicStoryAttemptPhase.Confirmed); var second = new CyclicStoryAttemptEntry(2, K(order: 1), CyclicStoryAttemptPhase.Pending);
        foreach (var bad in new CyclicStoryAttemptLedger?[] { null, new(default), new(ImmutableArray.Create(second, first)), new(ImmutableArray.Create(first, first)), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(0, K(), CyclicStoryAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(), (CyclicStoryAttemptPhase)99))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, null!, CyclicStoryAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(period: " "), CyclicStoryAttemptPhase.Confirmed))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(), CyclicStoryAttemptPhase.Confirmed), new CyclicStoryAttemptEntry(2, K(), CyclicStoryAttemptPhase.BusinessRejected))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(), CyclicStoryAttemptPhase.Pending), new CyclicStoryAttemptEntry(2, K(order: 1), CyclicStoryAttemptPhase.Unknown))), new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(), CyclicStoryAttemptPhase.InFlight), new CyclicStoryAttemptEntry(2, K(order: 1), CyclicStoryAttemptPhase.Pending))) })
        {
            Assert.False(CyclicStoryAttemptRules.IsValid(bad));
            foreach (var r in new[] { CyclicStoryAttemptRules.Reserve(bad, 3, K(order: 2)), CyclicStoryAttemptRules.MarkInFlight(bad, 1), CyclicStoryAttemptRules.SettleInFlight(bad, 1, CyclicStoryAttemptOutcome.Confirmed), CyclicStoryAttemptRules.ResolveUnknown(bad, 1, CyclicStoryAttemptOutcome.Confirmed) }) { Assert.False(r.Accepted); Assert.Equal("cyclic-story-attempt-state-invalid", r.Reason); Assert.Empty(r.State.Entries); }
        }
        Assert.Equal(pending, Reserve().State); Assert.Equal(pending.GetHashCode(), Reserve().State.GetHashCode()); Assert.Equal(first, first with { Key = new CyclicStoryAttemptKey(99, string.Concat("day", "-1"), 0) }); Assert.NotEqual(first, first with { Phase = CyclicStoryAttemptPhase.Unknown });
        var same = pending.Entries.Select(e => new CyclicStoryAttemptEntry(e.AttemptId, new CyclicStoryAttemptKey(e.Key.BatchId, new string(e.Key.PeriodKey.AsSpan()), e.Key.OrderIdx), e.Phase)).ToImmutableArray(); var copy = pending with { Entries = same }; Assert.Equal(pending, copy); Assert.Equal(pending.GetHashCode(), copy.GetHashCode()); Assert.NotEqual(pending, pending with { Entries = ImmutableArray.Create(pending.Entries[0] with { Phase = CyclicStoryAttemptPhase.Unknown }) });
        var sameInFlight = CyclicStoryAttemptRules.MarkInFlight(pending, 1); var anotherInFlight = CyclicStoryAttemptRules.MarkInFlight(copy, 1); Assert.Equal(sameInFlight.State, anotherInFlight.State); Assert.Equal(sameInFlight.State.GetHashCode(), anotherInFlight.State.GetHashCode());
    }

    private static CyclicStoryAttemptTransition ReservedBad(long id, CyclicStoryAttemptKey? key) => CyclicStoryAttemptRules.Reserve(Empty, id, key);
    private static CyclicStoryAttemptTransition SpecialOutcome(CyclicStoryAttemptOutcome outcome) => CyclicStoryAttemptRules.SettleInFlight(InFlight(), 1, outcome);

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = CyclicStoryAttemptRules.Reserve(Empty, 5, K());
        Assert.True(first.Accepted);
        var smaller = CyclicStoryAttemptRules.Reserve(first.State, 2, K(order: 1));
        Assert.False(smaller.Accepted); Assert.Equal("cyclic-story-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        var settled = CyclicStoryAttemptRules.SettleInFlight(CyclicStoryAttemptRules.MarkInFlight(first.State, 5).State, 5, CyclicStoryAttemptOutcome.Confirmed).State;
        Assert.True(CyclicStoryAttemptRules.Reserve(settled, 6, K(order: 1)).Accepted);
    }
}
