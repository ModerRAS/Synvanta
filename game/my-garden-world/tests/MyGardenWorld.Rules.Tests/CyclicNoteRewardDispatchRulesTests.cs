using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardDispatchRulesTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Eligible() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long id = 11, long batch = 99, string? period = null) => new(batch, period ?? Period, id);
    private static CyclicNoteAttemptLedger Pending(long attemptId = 7, CyclicNoteAttemptKey? key = null) => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, attemptId, key ?? K()).State;
    private static CyclicNoteRewardDispatchDecision Gate(CyclicNoteAttemptLedger? ledger = null, long id = 7, CyclicNoteRewardPolicy? policy = null, CyclicNoteRewardReadModel? model = null, string? period = null) => CyclicNoteRewardDispatchRules.Evaluate(ledger ?? Pending(), id, policy ?? On, model ?? Eligible(), period ?? Period);
    private static void AssertNo(CyclicNoteRewardDispatchDecision d, string reason) { Assert.False(d.Ready); Assert.Equal(reason, d.Reason); }

    [Fact]
    public void Fresh_eligible_claimable_target_keeps_pending_ready_without_mutating_it_or_requiring_first_slot_position()
    {
        var ledger = Pending(); var raw = ledger.Entries; var decision = Gate(ledger); Assert.True(decision.Ready); Assert.Equal("cyclic-note-dispatch-still-eligible", decision.Reason);
        Assert.Equal(raw, ledger.Entries); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(ledger.Entries).Phase); Assert.Equal(7, Assert.Single(ledger.Entries).AttemptId);
        var reordered = Model(S(33), S(11), S(22, done: CyclicNoteFact.No)); Assert.True(Gate(ledger, model: reordered).Ready); Assert.Equal(raw, ledger.Entries);
        Assert.False(CyclicNoteRewardCandidateRules.Evaluate(new(false), Eligible()).Eligible); AssertNo(Gate(ledger, policy: new(false)), "cyclic-note-reward-disabled");
    }

    [Fact]
    public void Invalid_missing_nonpending_and_terminal_attempts_never_receive_dispatch_readiness()
    {
        var eligible = Eligible(); var pending = Pending();
        AssertNo(CyclicNoteRewardDispatchRules.Evaluate(null, 7, On, eligible, Period), "cyclic-note-dispatch-attempt-state-invalid"); AssertNo(CyclicNoteRewardDispatchRules.Evaluate(new(default), 7, On, eligible, Period), "cyclic-note-dispatch-attempt-state-invalid");
        AssertNo(CyclicNoteRewardDispatchRules.Evaluate(CyclicNoteAttemptLedger.Empty, 7, On, eligible, Period), "cyclic-note-dispatch-attempt-not-found"); AssertNo(Gate(pending, id: 99, model: eligible), "cyclic-note-dispatch-attempt-not-found");
        var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, 7).State; AssertNo(Gate(inFlight), "cyclic-note-dispatch-attempt-not-pending");
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected, CyclicNoteAttemptOutcome.Unknown }) AssertNo(Gate(CyclicNoteAttemptRules.SettleInFlight(inFlight, 7, outcome).State), "cyclic-note-dispatch-attempt-not-pending");
        var resolved = CyclicNoteAttemptRules.ResolveUnknown(CyclicNoteAttemptRules.SettleInFlight(inFlight, 7, CyclicNoteAttemptOutcome.Unknown).State, 7, CyclicNoteAttemptOutcome.Confirmed).State; AssertNo(Gate(resolved), "cyclic-note-dispatch-attempt-not-pending");
        Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
    }

    [Fact]
    public void Default_off_candidate_failures_own_key_mismatch_stale_target_and_other_terminal_conflicts_block_without_mutating_actual_or_projected_ledger()
    {
        var ledger = Pending(); var before = Eligible();
        AssertNo(CyclicNoteRewardDispatchRules.Evaluate(ledger, 7, null, before, Period), "cyclic-note-reward-policy-missing"); AssertNo(CyclicNoteRewardDispatchRules.Evaluate(ledger, 7, On, null, Period), "cyclic-note-reward-model-missing");
        AssertNo(Gate(ledger, policy: On, model: before with { Phase = 1 }), "cyclic-note-phase-not-active"); AssertNo(Gate(ledger, policy: On, model: before with { RecvMapReadable = false }), "cyclic-note-recv-map-unreadable"); AssertNo(Gate(ledger, period: "\t"), "cyclic-note-admission-period-invalid");
        AssertNo(Gate(ledger, model: before with { BatchId = 100 }), "cyclic-note-dispatch-target-mismatch"); AssertNo(Gate(ledger, period: "other-day"), "cyclic-note-dispatch-target-mismatch");
        var claimed = Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33)); AssertNo(Gate(ledger, model: claimed), "cyclic-note-dispatch-target-not-claimable");
        var unfinished = Model(S(11, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)); AssertNo(Gate(ledger, model: unfinished), "cyclic-note-dispatch-target-not-claimable");
        var terminal22 = CyclicNoteAttemptRules.SettleInFlight(CyclicNoteAttemptRules.MarkInFlight(Pending(1, K(22)), 1).State, 1, CyclicNoteAttemptOutcome.Confirmed).State; var withConflict = CyclicNoteAttemptRules.Reserve(terminal22, 7, K(11)).State;
        AssertNo(Gate(withConflict, model: Model(S(11), S(22), S(33))), "cyclic-note-admission-target-already-recorded"); Assert.True(Gate(withConflict, model: Model(S(11), S(22, done: CyclicNoteFact.No), S(33, done: CyclicNoteFact.No))).Ready);
        Assert.Equal(2, withConflict.Entries.Length); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, withConflict.Entries[0].Phase); Assert.Equal(CyclicNoteAttemptPhase.Pending, withConflict.Entries[1].Phase); Assert.Equal(ledger.Entries, Pending().Entries);
    }
}