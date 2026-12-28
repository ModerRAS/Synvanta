using System.Collections.Immutable;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderHandinAttemptRulesTests
{
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static readonly SpecialOrderHandinAttemptLedger Empty = SpecialOrderHandinAttemptLedger.Empty;
    private static SpecialOrderHandinAttemptTransition Reserved(long id = 1, SpecialOrderKind kind = SpecialOrderKind.Satin, long npc = 1) => SpecialOrderHandinAttemptRules.Reserve(Empty, id, kind, Fp(npc));

    [Fact]
    public void Valid_empty_and_reservation_only_pending_and_blocks_parallel_or_duplicate_order_and_attempt_id()
    {
        Assert.True(SpecialOrderHandinAttemptRules.IsValid(Empty)); Assert.Empty(Empty.Entries); var one = Reserved(); Assert.True(one.Accepted); Assert.Equal("special-handin-attempt-reserved-in-memory", one.Reason); Assert.Single(one.State.Entries); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, one.State.Entries[0].Phase); Assert.Equal(1, one.State.Entries[0].AttemptId); Assert.Equal(SpecialOrderKind.Satin, one.State.Entries[0].Kind); Assert.True(SpecialOrderHandinAttemptRules.IsValid(one.State));
        foreach (var (id, kind, npc, reason) in new[] { (2L, SpecialOrderKind.Satin, 2L, "special-handin-attempt-unresolved-blocks"), (1L, SpecialOrderKind.Decorate, 2L, "special-handin-attempt-id-already-recorded") }) { var r = SpecialOrderHandinAttemptRules.Reserve(one.State, id, kind, Fp(npc)); Assert.False(r.Accepted); Assert.Equal(reason, r.Reason); Assert.Equal(one.State, r.State); }
        var badId = SpecialOrderHandinAttemptRules.Reserve(Empty, 0, SpecialOrderKind.Satin, Fp()); Assert.False(badId.Accepted); Assert.Equal("special-handin-attempt-id-invalid", badId.Reason); Assert.Empty(badId.State.Entries);
        var badKind = SpecialOrderHandinAttemptRules.Reserve(Empty, 1, (SpecialOrderKind)9, Fp()); Assert.False(badKind.Accepted); Assert.Equal("special-handin-attempt-kind-invalid", badKind.Reason); Assert.Empty(badKind.State.Entries);
        var badFp = SpecialOrderHandinAttemptRules.Reserve(Empty, 1, SpecialOrderKind.Satin, null); Assert.False(badFp.Accepted); Assert.Equal("special-handin-attempt-fingerprint-invalid", badFp.Reason); Assert.Empty(badFp.State.Entries);
    }

    [Fact]
    public void Explicit_pending_inflight_and_outcomes_have_strict_phase_order_and_unknown_resolves_only_explicitly()
    {
        var pending = Reserved().State; var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(pending, 1); Assert.True(inFlight.Accepted); Assert.Equal("special-handin-attempt-inflight", inFlight.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.InFlight, inFlight.State.Entries[0].Phase); Assert.Equal("special-handin-attempt-not-found", SpecialOrderHandinAttemptRules.MarkInFlight(pending, 2).Reason); Assert.Equal("special-handin-attempt-not-found", SpecialOrderHandinAttemptRules.MarkInFlight(pending, 9).Reason); Assert.Equal("special-handin-attempt-id-invalid", SpecialOrderHandinAttemptRules.MarkInFlight(pending, 0).Reason);
        Assert.Equal("special-handin-attempt-not-inflight", SpecialOrderHandinAttemptRules.SettleInFlight(pending, 1, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.Equal("special-handin-attempt-outcome-invalid", SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 1, (SpecialOrderHandinOutcome)99).Reason); Assert.Equal("special-handin-attempt-not-found", SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 2, SpecialOrderHandinOutcome.Confirmed).Reason);
        var confirmed = SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 1, SpecialOrderHandinOutcome.Confirmed); Assert.True(confirmed.Accepted); Assert.Equal("special-handin-attempt-confirmed", confirmed.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase); Assert.Equal("special-handin-attempt-order-already-recorded", SpecialOrderHandinAttemptRules.Reserve(confirmed.State, 2, SpecialOrderKind.Satin, Fp()).Reason); Assert.True(SpecialOrderHandinAttemptRules.Reserve(confirmed.State, 2, SpecialOrderKind.Satin, Fp(npc: 9)).Accepted); Assert.True(SpecialOrderHandinAttemptRules.Reserve(confirmed.State, 2, SpecialOrderKind.Decorate, Fp()).Accepted);
        Assert.Equal("special-handin-attempt-not-inflight", SpecialOrderHandinAttemptRules.SettleInFlight(confirmed.State, 1, SpecialOrderHandinOutcome.BusinessRejected).Reason); Assert.Equal("special-handin-attempt-not-pending", SpecialOrderHandinAttemptRules.MarkInFlight(confirmed.State, 1).Reason);
        var rejected = SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 1, SpecialOrderHandinOutcome.BusinessRejected); Assert.Equal("special-handin-attempt-business-rejected", rejected.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, rejected.State.Entries[0].Phase);
        var unknown = SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 1, SpecialOrderHandinOutcome.Unknown); Assert.True(unknown.Accepted); Assert.Equal("special-handin-attempt-unknown", unknown.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Unknown, unknown.State.Entries[0].Phase); Assert.Equal("special-handin-attempt-unresolved-blocks", SpecialOrderHandinAttemptRules.Reserve(unknown.State, 2, SpecialOrderKind.Decorate, Fp(npc: 9)).Reason); Assert.Equal("special-handin-attempt-unresolved-blocks", SpecialOrderHandinAttemptRules.Reserve(unknown.State, 2, SpecialOrderKind.Decorate, Fp()).Reason);
        Assert.Equal("special-handin-attempt-not-unknown", SpecialOrderHandinAttemptRules.ResolveUnknown(inFlight.State, 1, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.Equal("special-handin-attempt-not-unknown", SpecialOrderHandinAttemptRules.ResolveUnknown(confirmed.State, 1, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.Equal("special-handin-attempt-outcome-invalid", SpecialOrderHandinAttemptRules.ResolveUnknown(unknown.State, 1, SpecialOrderHandinOutcome.Unknown).Reason); Assert.Equal("special-handin-attempt-outcome-invalid", SpecialOrderHandinAttemptRules.ResolveUnknown(unknown.State, 1, (SpecialOrderHandinOutcome)0).Reason); Assert.Equal("special-handin-attempt-id-invalid", SpecialOrderHandinAttemptRules.ResolveUnknown(unknown.State, -1, SpecialOrderHandinOutcome.Confirmed).Reason);
        var resolved = SpecialOrderHandinAttemptRules.ResolveUnknown(unknown.State, 1, SpecialOrderHandinOutcome.Confirmed); Assert.True(resolved.Accepted); Assert.Equal("special-handin-attempt-unknown-resolved-confirmed", resolved.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, resolved.State.Entries[0].Phase); Assert.Equal("special-handin-attempt-not-unknown", SpecialOrderHandinAttemptRules.ResolveUnknown(resolved.State, 1, SpecialOrderHandinOutcome.BusinessRejected).Reason); var unknownRejected = SpecialOrderHandinAttemptRules.ResolveUnknown(unknown.State, 1, SpecialOrderHandinOutcome.BusinessRejected); Assert.Equal("special-handin-attempt-unknown-resolved-business-rejected", unknownRejected.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, unknownRejected.State.Entries[0].Phase);
    }

    [Fact]
    public void Invalid_state_duplicate_keys_multi_unresolved_sorting_and_value_equality_are_enforced_without_sending()
    {
        var firstPending = Reserved(2, SpecialOrderKind.Decorate, 2).State;
        var firstInFlight = SpecialOrderHandinAttemptRules.MarkInFlight(firstPending, 2).State;
        var first = SpecialOrderHandinAttemptRules.SettleInFlight(firstInFlight, 2, SpecialOrderHandinOutcome.BusinessRejected).State;
        var good = SpecialOrderHandinAttemptRules.Reserve(first, 5, SpecialOrderKind.Satin, Fp()).State;
        Assert.Equal(new long[] { 2, 5 }, good.Entries.Select(e => e.AttemptId));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(null));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(new SpecialOrderHandinAttemptLedger(default)));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(good.Entries[1], good.Entries[0]) }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(good.Entries[0], good.Entries[0]) }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(firstPending.Entries[0], new SpecialOrderHandinAttemptEntry(3, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Pending)) }));
        var pendingDuplicateKey = ImmutableArray.Create(
            new SpecialOrderHandinAttemptEntry(1, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Pending),
            new SpecialOrderHandinAttemptEntry(2, SpecialOrderKind.Satin, Fp(npc: 2), SpecialOrderHandinAttemptPhase.Pending));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(SpecialOrderHandinAttemptLedger.Empty with { Entries = pendingDuplicateKey }));
        var duplicateKeyTerminal = ImmutableArray.Create(
            new SpecialOrderHandinAttemptEntry(1, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed),
            new SpecialOrderHandinAttemptEntry(2, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(SpecialOrderHandinAttemptLedger.Empty with { Entries = duplicateKeyTerminal }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(new SpecialOrderHandinAttemptEntry(1, (SpecialOrderKind)9, Fp(), SpecialOrderHandinAttemptPhase.Confirmed)) }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(new SpecialOrderHandinAttemptEntry(0, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed)) }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(new SpecialOrderHandinAttemptEntry(1, SpecialOrderKind.Satin, null!, SpecialOrderHandinAttemptPhase.Confirmed)) }));
        Assert.False(SpecialOrderHandinAttemptRules.IsValid(good with { Entries = ImmutableArray.Create(new SpecialOrderHandinAttemptEntry(1, SpecialOrderKind.Satin, Fp(), (SpecialOrderHandinAttemptPhase)99)) }));
        var invalid = SpecialOrderHandinAttemptLedger.Empty with { Entries = duplicateKeyTerminal };
        foreach (var r in new[] { SpecialOrderHandinAttemptRules.Reserve(invalid, 3, SpecialOrderKind.Decorate, Fp(npc: 8)), SpecialOrderHandinAttemptRules.MarkInFlight(invalid, 1), SpecialOrderHandinAttemptRules.SettleInFlight(invalid, 1, SpecialOrderHandinOutcome.Confirmed), SpecialOrderHandinAttemptRules.ResolveUnknown(invalid, 1, SpecialOrderHandinOutcome.Confirmed) })
        { Assert.False(r.Accepted); Assert.Equal("special-handin-attempt-state-invalid", r.Reason); Assert.Empty(r.State.Entries); }
        Assert.Equal(good, SpecialOrderHandinAttemptRules.Reserve(first, 5, SpecialOrderKind.Satin, Fp()).State);
        Assert.Equal(good.GetHashCode(), SpecialOrderHandinAttemptRules.Reserve(first, 5, SpecialOrderKind.Satin, Fp()).State.GetHashCode());
        Assert.Equal(good, good with { });
        var copy = good with { Entries = good.Entries.Select(e => e with { Fingerprint = Fp(e.Fingerprint.NpcId) }).ToImmutableArray() };
        Assert.Equal(good, copy);
        Assert.NotEqual(good, good with { Entries = good.Entries.SetItem(0, good.Entries[0] with { Phase = SpecialOrderHandinAttemptPhase.Unknown }) });
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = SpecialOrderHandinAttemptRules.Reserve(Empty, 5, SpecialOrderKind.Satin, Fp());
        Assert.True(first.Accepted);
        var smaller = SpecialOrderHandinAttemptRules.Reserve(first.State, 2, SpecialOrderKind.Satin, Fp(npc: 9));
        Assert.False(smaller.Accepted); Assert.Equal("special-handin-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        var settled = SpecialOrderHandinAttemptRules.SettleInFlight(SpecialOrderHandinAttemptRules.MarkInFlight(first.State, 5).State, 5, SpecialOrderHandinOutcome.Confirmed).State;
        Assert.True(SpecialOrderHandinAttemptRules.Reserve(settled, 6, SpecialOrderKind.Satin, Fp(npc: 9)).Accepted);
    }
}
