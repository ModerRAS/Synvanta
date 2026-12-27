using System.Collections.Immutable;
using System.Reflection;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardClaimPreparationRulesTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long id = 11, long batch = 99) => new(batch, Period, id);
    private static CyclicNoteAttemptLedger Pending(long attemptId = 7, CyclicNoteAttemptKey? key = null) => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, attemptId, key ?? K()).State;
    private static CyclicNoteAttemptLedger InFlight(long attemptId = 7) => CyclicNoteAttemptRules.MarkInFlight(Pending(attemptId), attemptId).State;
    private static CyclicNoteRewardClaimPreparation Prep(CyclicNoteAttemptLedger? ledger = null, long id = 7, CyclicNoteRewardPolicy? policy = null, CyclicNoteRewardReadModel? model = null, string? period = null) => CyclicNoteRewardClaimPreparationRules.Evaluate(ledger ?? InFlight(), id, policy ?? On, model ?? Before(), period ?? Period);
    private static void AssertNo(CyclicNoteRewardClaimPreparation d, string reason) { Assert.False(d.Ready); Assert.Equal(reason, d.Reason); Assert.Null(d.Request); }

    [Fact]
    public void Actual_inflight_entry_with_fresh_eligibility_yields_inert_exact_request_fields_without_changing_ledger()
    {
        var ledger = InFlight(); var entries = ledger.Entries;
        var ready = Prep(ledger); Assert.True(ready.Ready); Assert.Equal("cyclic-note-claim-request-ready", ready.Reason);
        var request = Assert.IsType<CyclicNoteRewardClaimRequest>(ready.Request); Assert.Equal(7, request.AttemptId); Assert.Equal(99, request.BatchId); Assert.Equal(11, request.TaskId); Assert.Equal(Period, request.PeriodKey);
        Assert.Equal(entries, ledger.Entries); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(ledger.Entries).Phase);
        var reordered = Model(S(33), S(11), S(22, done: CyclicNoteFact.No)); Assert.Equal(request, Assert.IsType<CyclicNoteRewardClaimRequest>(Prep(ledger, model: reordered).Request)); Assert.Equal(entries, ledger.Entries);
        var methods = typeof(CyclicNoteRewardClaimPreparationRules).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly); Assert.Equal("Evaluate", Assert.Single(methods).Name);
        var fields = typeof(CyclicNoteRewardClaimRequest).GetProperties(); Assert.Equal(4, fields.Length); Assert.Equal("AttemptId", fields[0].Name); Assert.Equal("BatchId", fields[1].Name); Assert.Equal("TaskId", fields[2].Name); Assert.Equal("PeriodKey", fields[3].Name);
    }

    [Fact]
    public void Invalid_missing_and_every_noninflight_state_never_yield_a_request()
    {
        AssertNo(CyclicNoteRewardClaimPreparationRules.Evaluate(null, 7, On, Before(), Period), "cyclic-note-claim-request-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimPreparationRules.Evaluate(new(default), 7, On, Before(), Period), "cyclic-note-claim-request-attempt-state-invalid");
        AssertNo(Prep(CyclicNoteAttemptLedger.Empty), "cyclic-note-claim-request-attempt-not-found"); AssertNo(Prep(id: 99), "cyclic-note-claim-request-attempt-not-found");
        var pending = Pending(); AssertNo(Prep(pending), "cyclic-note-claim-request-attempt-not-inflight"); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
        var inFlight = InFlight(); foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected, CyclicNoteAttemptOutcome.Unknown }) AssertNo(Prep(CyclicNoteAttemptRules.SettleInFlight(inFlight, 7, outcome).State), "cyclic-note-claim-request-attempt-not-inflight");
        var unknown = CyclicNoteAttemptRules.SettleInFlight(inFlight, 7, CyclicNoteAttemptOutcome.Unknown).State; AssertNo(Prep(CyclicNoteAttemptRules.ResolveUnknown(unknown, 7, CyclicNoteAttemptOutcome.Confirmed).State), "cyclic-note-claim-request-attempt-not-inflight");
        Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inFlight.Entries).Phase);
    }

    [Fact]
    public void Fresh_policy_snapshot_own_batch_period_target_and_other_terminal_conflicts_are_enforced_without_mutating_inputs()
    {
        var ledger = InFlight(); var before = Before(); var raw = ledger.Entries;
        AssertNo(Prep(policy: new(false)), "cyclic-note-reward-disabled"); AssertNo(CyclicNoteRewardClaimPreparationRules.Evaluate(ledger, 7, null, before, Period), "cyclic-note-reward-policy-missing"); AssertNo(CyclicNoteRewardClaimPreparationRules.Evaluate(ledger, 7, On, null, Period), "cyclic-note-reward-model-missing");
        AssertNo(Prep(model: before with { Phase = 1 }), "cyclic-note-phase-not-active"); AssertNo(Prep(model: before with { RecvMapReadable = false }), "cyclic-note-recv-map-unreadable"); AssertNo(Prep(period: "\t"), "cyclic-note-admission-period-invalid");
        AssertNo(Prep(model: before with { BatchId = 100 }), "cyclic-note-dispatch-target-mismatch"); AssertNo(Prep(period: "other-day"), "cyclic-note-dispatch-target-mismatch"); AssertNo(Prep(model: After()), "cyclic-note-dispatch-target-not-claimable");
        var unfinished = Model(S(11, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)); AssertNo(Prep(model: unfinished), "cyclic-note-dispatch-target-not-claimable");
        var terminal22 = CyclicNoteAttemptRules.SettleInFlight(CyclicNoteAttemptRules.MarkInFlight(Pending(1, K(22)), 1).State, 1, CyclicNoteAttemptOutcome.Confirmed).State; var withConflict = CyclicNoteAttemptRules.MarkInFlight(CyclicNoteAttemptRules.Reserve(terminal22, 7, K(11)).State, 7).State;
        AssertNo(Prep(withConflict, model: Model(S(11), S(22), S(33))), "cyclic-note-admission-target-already-recorded"); Assert.True(Prep(withConflict, model: Model(S(11), S(22, done: CyclicNoteFact.No), S(33, done: CyclicNoteFact.No))).Ready);
        Assert.Equal(raw, ledger.Entries); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(ledger.Entries).Phase); Assert.Equal(2, withConflict.Entries.Length); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, withConflict.Entries[0].Phase); Assert.Equal(CyclicNoteAttemptPhase.InFlight, withConflict.Entries[1].Phase);
    }
}