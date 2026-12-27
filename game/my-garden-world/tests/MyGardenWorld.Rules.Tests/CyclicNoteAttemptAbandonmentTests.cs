using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteAttemptAbandonmentTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptLedger Pending(long id = 1, long task = 11) => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, K(task)).State;
    private static CyclicNoteAttemptLedger Abandoned(long id = 1, long task = 11) => CyclicNoteAttemptRules.AbandonPending(Pending(id, task), id, true).State;
    private static void AssertNo(CyclicNoteAttemptTransition transition, string reason, CyclicNoteAttemptLedger? observed = null) { _ = observed; Assert.False(transition.Accepted); Assert.Equal(reason, transition.Reason); }

    [Fact]
    public void Explicit_never_dispatched_confirmation_abandons_only_actual_pending_and_phase_six_persists_via_v1_codec()
    {
        var pending = Pending(); var before = pending.Entries;
        var unconfirmed = CyclicNoteAttemptRules.AbandonPending(pending, 1, false); AssertNo(unconfirmed, "cyclic-note-attempt-abandon-dispatch-unconfirmed", pending);
        var accepted = CyclicNoteAttemptRules.AbandonPending(pending, 1, true); Assert.True(accepted.Accepted); Assert.Equal("cyclic-note-attempt-abandoned", accepted.Reason); var abandoned = accepted.State;
        var entry = Assert.Single(abandoned.Entries); Assert.Equal(1, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, entry.Phase); Assert.Equal(6, (int)CyclicNoteAttemptPhase.Abandoned); Assert.True(CyclicNoteAttemptRules.IsValid(abandoned));
        Assert.Equal(before, pending.Entries); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase); AssertNo(CyclicNoteAttemptRules.AbandonPending(abandoned, 1, false), "cyclic-note-attempt-not-pending", abandoned); AssertNo(CyclicNoteAttemptRules.AbandonPending(abandoned, 1, true), "cyclic-note-attempt-not-pending", abandoned);
        var json = CyclicNoteAttemptCodec.Serialize(abandoned); Assert.StartsWith("{\"version\":2,", json, StringComparison.Ordinal); Assert.Contains("\"phase\":6", json, StringComparison.Ordinal); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(json, out var decoded, out var error)); Assert.Null(error); Assert.NotNull(decoded); Assert.Equal(abandoned.Entries, decoded!.Entries); Assert.True(CyclicNoteAttemptRules.IsValid(decoded)); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, Assert.Single(decoded.Entries).Phase);
    }

    [Fact]
    public void Invalid_ledgers_ids_nonpending_and_every_other_phase_or_outcome_cannot_be_abandoned()
    {
        var pending = Pending();
        AssertNo(CyclicNoteAttemptRules.AbandonPending(null, 1, true), "cyclic-note-attempt-state-invalid", pending); Assert.False(CyclicNoteAttemptRules.AbandonPending(new(default), 1, true).Accepted); var malformed = new CyclicNoteAttemptLedger(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(), (CyclicNoteAttemptPhase)7))); AssertNo(CyclicNoteAttemptRules.AbandonPending(malformed, 1, true), "cyclic-note-attempt-state-invalid", pending); Assert.False(CyclicNoteAttemptRules.IsValid(malformed));
        AssertNo(CyclicNoteAttemptRules.AbandonPending(pending, 0, true), "cyclic-note-attempt-id-invalid", pending); AssertNo(CyclicNoteAttemptRules.AbandonPending(pending, 99, true), "cyclic-note-attempt-not-found", pending);
        var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, 1).State; AssertNo(CyclicNoteAttemptRules.AbandonPending(inFlight, 1, true), "cyclic-note-attempt-not-pending", inFlight);
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected, CyclicNoteAttemptOutcome.Unknown }) { var terminal = CyclicNoteAttemptRules.SettleInFlight(inFlight, 1, outcome).State; AssertNo(CyclicNoteAttemptRules.AbandonPending(terminal, 1, true), "cyclic-note-attempt-not-pending", terminal); }
        var unknown = CyclicNoteAttemptRules.SettleInFlight(inFlight, 1, CyclicNoteAttemptOutcome.Unknown).State; var resolved = CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.Confirmed).State; AssertNo(CyclicNoteAttemptRules.AbandonPending(resolved, 1, true), "cyclic-note-attempt-not-pending", resolved);
        Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
    }

    [Fact]
    public void Abandoned_target_is_filtered_from_admission_and_allows_next_pending_to_gate_and_prepare_without_ever_becoming_claimed()
    {
        var abandoned = Abandoned(); var before = Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
        var filtered = CyclicNoteRewardAdmissionRules.Evaluate(On, before, abandoned, Period); Assert.True(filtered.Eligible); Assert.Equal("cyclic-note-admission-further-checks-candidates", filtered.Reason); Assert.Equal(33, Assert.Single(filtered.Candidates).TaskId);
        var onlyAbandoned = Model(S(11), S(22, done: CyclicNoteFact.No), S(33, done: CyclicNoteFact.No)); var none = CyclicNoteRewardAdmissionRules.Evaluate(On, onlyAbandoned, abandoned, Period); Assert.False(none.Eligible); Assert.Equal("cyclic-note-admission-no-unattempted-candidate", none.Reason); Assert.Empty(none.Candidates);
        var otherPeriod = CyclicNoteRewardAdmissionRules.Evaluate(On, before, abandoned, "other-day"); Assert.True(otherPeriod.Eligible); Assert.Equal(new long[] { 11, 33 }, otherPeriod.Candidates.Select(c => c.TaskId)); var otherBatch = CyclicNoteRewardAdmissionRules.Evaluate(On, before with { BatchId = 100 }, abandoned, Period); Assert.True(otherBatch.Eligible); Assert.Equal(new long[] { 11, 33 }, otherBatch.Candidates.Select(c => c.TaskId));
        var confirmed22 = CyclicNoteAttemptRules.SettleInFlight(CyclicNoteAttemptRules.MarkInFlight(Pending(3, 22), 3).State, 3, CyclicNoteAttemptOutcome.Confirmed).State; var mixed = CyclicNoteAttemptRules.Reserve(confirmed22, 1, K(11)).State; mixed = CyclicNoteAttemptRules.AbandonPending(mixed, 1, true).State; var conflict = CyclicNoteRewardAdmissionRules.Evaluate(On, Model(S(11), S(22), S(33)), mixed, Period); Assert.False(conflict.Eligible); Assert.Equal("cyclic-note-admission-target-already-recorded", conflict.Reason); Assert.Empty(conflict.Candidates);
        var next = CyclicNoteAttemptRules.Reserve(abandoned, 2, K(33)).State; Assert.Equal(new long[] { 1, 2 }, next.Entries.Select(e => e.AttemptId)); Assert.Equal(new[] { CyclicNoteAttemptPhase.Abandoned, CyclicNoteAttemptPhase.Pending }, next.Entries.Select(e => e.Phase));
        var gate = CyclicNoteRewardDispatchRules.Evaluate(next, 2, On, before, Period); Assert.True(gate.Ready); Assert.Equal("cyclic-note-dispatch-still-eligible", gate.Reason);
        var inFlight = CyclicNoteAttemptRules.MarkInFlight(next, 2).State; var request = CyclicNoteRewardClaimPreparationRules.Evaluate(inFlight, 2, On, before, Period); Assert.True(request.Ready); Assert.Equal(new CyclicNoteRewardClaimRequest(2, 99, 33, Period), request.Request);
        Assert.Equal("cyclic-note-claim-request-attempt-not-inflight", CyclicNoteRewardClaimPreparationRules.Evaluate(inFlight, 1, On, before, Period).Reason); Assert.Equal("cyclic-note-confirmation-attempt-not-inflight", CyclicNoteRewardConfirmationRules.Evaluate(inFlight, 1, before, before with { Slots = ImmutableArray.Create(S(11, CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33)) }, true, true).Reason); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, abandoned.Entries[0].Phase); Assert.Equal(2, inFlight.Entries.Length);
    }
}