using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardAdmissionRulesTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note-day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes, CyclicNoteFact claimed = CyclicNoteFact.No) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel One() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33, ready: CyclicNoteFact.No));
    private static CyclicNoteRewardReadModel Three() => Model(S(11), S(22), S(33));
    private static CyclicNoteAttemptKey K(long task = 11, string? period = null, long batch = 99) => new(batch, period ?? Period, task);
    private static CyclicNoteAttemptLedger Confirmed(long id = 1, CyclicNoteAttemptKey? key = null) { var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, key ?? K()).State; var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, id).State; return CyclicNoteAttemptRules.SettleInFlight(inFlight, id, CyclicNoteAttemptOutcome.Confirmed).State; }
    private static CyclicNoteAttemptLedger Rejected(long id = 1, CyclicNoteAttemptKey? key = null) { var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, key ?? K()).State; var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, id).State; return CyclicNoteAttemptRules.SettleInFlight(inFlight, id, CyclicNoteAttemptOutcome.BusinessRejected).State; }
    private static CyclicNoteAttemptLedger Unknown(long id = 1, CyclicNoteAttemptKey? key = null) { var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, key ?? K(task: 88)).State; var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, id).State; return CyclicNoteAttemptRules.SettleInFlight(inFlight, id, CyclicNoteAttemptOutcome.Unknown).State; }
    private static CyclicNoteRewardAdmissionDecision Decide(CyclicNoteRewardPolicy? policy = null, CyclicNoteRewardReadModel? model = null, CyclicNoteAttemptLedger? ledger = null, string? period = " note-day ") => CyclicNoteRewardAdmissionRules.Evaluate(policy ?? On, model ?? One(), ledger ?? CyclicNoteAttemptLedger.Empty, period);
    private static void AssertNo(CyclicNoteRewardAdmissionDecision d, string reason) { Assert.False(d.Eligible); Assert.Equal(reason, d.Reason); Assert.Empty(d.Candidates); }

    [Fact]
    public void Valid_empty_or_unrelated_terminal_ledger_admits_claimable_candidates_in_order_as_further_checks()
    {
        var one = Decide(); Assert.True(one.Eligible); Assert.Equal("cyclic-note-admission-further-checks-candidates", one.Reason); Assert.Equal(11, Assert.Single(one.Candidates).TaskId);
        var three = Decide(model: Three()); Assert.True(three.Eligible); Assert.Equal(new long[] { 11, 22, 33 }, three.Candidates.Select(c => c.TaskId));
        Assert.True(Decide(ledger: Confirmed(key: K(task: 22))).Eligible); Assert.True(Decide(ledger: Confirmed(key: K(task: 11, period: "other"))).Eligible); Assert.True(Decide(ledger: Confirmed(key: K(task: 11, batch: 100))).Eligible);
        Assert.True(Decide(ledger: Confirmed(key: K(task: 11, period: " note-day"))).Eligible); Assert.True(Decide(ledger: Rejected(key: K(task: 22))).Eligible);
        Assert.Empty(CyclicNoteAttemptLedger.Empty.Entries); Assert.Equal(1, KnownSlots(Rejected(key: K(task: 22))));
    }

    [Fact]
    public void Default_off_and_candidate_selection_failures_precede_ledger_checks_while_green_requires_valid_ledger_and_nonblank_period()
    {
        AssertNo(CyclicNoteRewardAdmissionRules.Evaluate(null, One(), null, null), "cyclic-note-reward-policy-missing");
        AssertNo(CyclicNoteRewardAdmissionRules.Evaluate(new(false), One(), null, null), "cyclic-note-reward-disabled");
        AssertNo(Decide(model: One() with { Phase = 1 }, ledger: null), "cyclic-note-phase-not-active");
        AssertNo(Decide(model: One() with { RecvMapReadable = false }, ledger: null), "cyclic-note-recv-map-unreadable");
        AssertNo(Decide(model: Model(S(1), S(2), S(3), S(4)), ledger: null), "cyclic-note-task-slot-shape-invalid");
        AssertNo(Decide(model: Model(S(1, done: CyclicNoteFact.No), S(2, ready: CyclicNoteFact.No), S(3, claimed: CyclicNoteFact.Yes)), ledger: null), "cyclic-note-no-claimable-task");
        var invalidLedger = Confirmed() with { Entries = ImmutableArray.Create(new CyclicNoteAttemptEntry(1, K(period: ""), CyclicNoteAttemptPhase.Confirmed)) };
        foreach (var bad in new CyclicNoteAttemptLedger?[] { null, new(default), invalidLedger }) AssertNo(CyclicNoteRewardAdmissionRules.Evaluate(On, One(), bad, Period), "cyclic-note-attempt-state-invalid");
        foreach (var period in new string?[] { null, "", "  ", "\t" }) AssertNo(Decide(period: period), "cyclic-note-admission-period-invalid");
        AssertNo(Decide(ledger: Confirmed(key: K())), "cyclic-note-admission-target-already-recorded"); Assert.True(Decide(model: Model(S(11, done: CyclicNoteFact.No), S(22), S(33))).Eligible);
    }

    [Fact]
    public void Any_unresolved_attempt_globally_blocks_and_any_proposed_task_already_recorded_rejects_every_candidate()
    {
        var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K(task: 88)).State; AssertNo(Decide(ledger: pending), "cyclic-note-attempt-unresolved-blocks");
        var unknown = Unknown(); AssertNo(Decide(ledger: unknown), "cyclic-note-attempt-unresolved-blocks"); Assert.True(Decide(ledger: CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.Confirmed).State).Eligible);
        AssertNo(Decide(model: Three(), ledger: Confirmed(key: K(task: 22))), "cyclic-note-admission-target-already-recorded"); AssertNo(Decide(model: Three(), ledger: Confirmed(key: K(task: 11))), "cyclic-note-admission-target-already-recorded"); AssertNo(Decide(model: Three(), ledger: Confirmed(key: K(task: 33))), "cyclic-note-admission-target-already-recorded");
        AssertNo(Decide(model: Three(), ledger: Rejected(key: K(task: 22))), "cyclic-note-admission-target-already-recorded"); AssertNo(Decide(model: Three(), ledger: Confirmed(key: K(task: 22, period: " note-day "))), "cyclic-note-admission-target-already-recorded"); Assert.True(Decide(model: Three(), ledger: Confirmed(key: K(task: 22, batch: 100))).Eligible);
        var pendingSame = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K(task: 11)).State; AssertNo(Decide(ledger: pendingSame), "cyclic-note-attempt-unresolved-blocks");
        var blockedByConfirmed = CyclicNoteAttemptRules.Reserve(Confirmed(key: K(task: 88)), 2, K(task: 22)).State; AssertNo(Decide(ledger: blockedByConfirmed), "cyclic-note-attempt-unresolved-blocks");
        Assert.True(Decide(ledger: Confirmed(key: K(task: 88))).Eligible);
    }

    [Fact]
    public void Admission_is_read_only_preserves_candidate_order_and_never_authorizes_natural_completion_or_a_reward_rpc()
    {
        var before = Confirmed(key: K(task: 22)); var snapshot = before.Entries; var admitted = Decide(model: Three(), ledger: before); Assert.Equal("cyclic-note-admission-target-already-recorded", admitted.Reason); Assert.Empty(admitted.Candidates);
        var unrelated = Confirmed(key: K(task: 88)); var unrelatedSnapshot = unrelated.Entries; var ok = Decide(model: Three(), ledger: unrelated); Assert.True(ok.Eligible); Assert.Equal(new long[] { 11, 22, 33 }, ok.Candidates.Select(c => c.TaskId)); Assert.Equal(unrelatedSnapshot, unrelated.Entries); Assert.Equal(snapshot, before.Entries);
        var slotOrder = Decide(model: Model(S(33), S(11), S(22)), ledger: CyclicNoteAttemptLedger.Empty); Assert.Equal(new long[] { 33, 11, 22 }, slotOrder.Candidates.Select(c => c.TaskId));
        Assert.DoesNotContain(typeof(CyclicNoteRewardAdmissionRules).GetMethods(), m => m.Name.Contains("Reserve", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Send", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Natural", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Enter", StringComparison.OrdinalIgnoreCase));
        Assert.Single(typeof(CyclicNoteRewardPolicy).GetProperties()); Assert.False(new CyclicNoteRewardPolicy().RewardClaimEnabled); AssertNo(Decide(policy: new(false)), "cyclic-note-reward-disabled");
    }

    private static int KnownSlots(CyclicNoteAttemptLedger ledger) => ledger.Entries.Count(e => e.Key.BatchId == 99 && e.Key.PeriodKey == Period);
}