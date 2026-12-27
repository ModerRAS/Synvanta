using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicStoryOrderAdmissionRulesTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly CyclicStoryOrderPolicy Highest = new(true, true);
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryAttemptKey K(long order = 0, string period = " day key ", long batch = 99) => new(batch, period, order);
    private static CyclicStoryAttemptLedger Confirmed(long id = 1, CyclicStoryAttemptKey? key = null) { var pending = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, id, key ?? K()).State; var inFlight = CyclicStoryAttemptRules.MarkInFlight(pending, id).State; return CyclicStoryAttemptRules.SettleInFlight(inFlight, id, CyclicStoryAttemptOutcome.Confirmed).State; }
    private static CyclicStoryAttemptLedger Unknown(long id = 1, CyclicStoryAttemptKey? key = null) { var pending = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, id, key ?? K(order: 8)).State; var inFlight = CyclicStoryAttemptRules.MarkInFlight(pending, id).State; return CyclicStoryAttemptRules.SettleInFlight(inFlight, id, CyclicStoryAttemptOutcome.Unknown).State; }
    private static CyclicStoryAttemptLedger BusinessRejected(long id = 1, CyclicStoryAttemptKey? key = null) { var pending = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, id, key ?? K(order: 8)).State; var inFlight = CyclicStoryAttemptRules.MarkInFlight(pending, id).State; return CyclicStoryAttemptRules.SettleInFlight(inFlight, id, CyclicStoryAttemptOutcome.BusinessRejected).State; }
    private static CyclicStoryOrderAdmissionDecision Decide(CyclicStoryOrderPolicy? policy = null, CyclicStoryOrderReadModel? model = null, CyclicStoryAttemptLedger? ledger = null, string? period = " day key ") => CyclicStoryOrderAdmissionRules.Evaluate(policy ?? On, model ?? Model(O(0), O(1), O(2), O(3)), ledger ?? CyclicStoryAttemptLedger.Empty, period);
    private static void AssertBlocked(CyclicStoryOrderAdmissionDecision d, string reason) { Assert.False(d.Eligible); Assert.Equal(reason, d.Reason); Assert.Empty(d.Candidates); }

    [Fact]
    public void Fresh_selection_with_valid_empty_or_unrelated_terminal_ledger_admits_whole_candidate_list_as_further_checks()
    {
        var empty = Decide(); Assert.True(empty.Eligible); Assert.Equal("cyclic-story-admission-further-checks-candidates", empty.Reason); Assert.Equal(new long[] { 0, 1, 2 }, empty.Candidates.Select(c => c.OrderIdx)); Assert.Equal(new long?[] { 10, 10, 10 }, empty.Candidates.Select(c => c.EstimatedExperience));
        var unrelated = Decide(ledger: Confirmed(key: K(order: 8, period: "other", batch: 99))); Assert.True(unrelated.Eligible); Assert.Equal(3, unrelated.Candidates.Length);
        var otherBatch = Decide(ledger: Confirmed(key: K(order: 0, period: " day key ", batch: 100))); Assert.True(otherBatch.Eligible);
        var otherPeriod = Decide(ledger: Confirmed(key: K(order: 0, period: " day key", batch: 99))); Assert.True(otherPeriod.Eligible);
        var modelWithSkip = Model(O(0, attempted: true), O(1), O(2)); var skipped = Decide(model: modelWithSkip, ledger: Confirmed(key: K(order: 0))); Assert.True(skipped.Eligible); Assert.Equal(new long[] { 1, 2 }, skipped.Candidates.Select(c => c.OrderIdx));
        Assert.Empty(CyclicStoryAttemptLedger.Empty.Entries); Assert.Empty(Confirmed().Entries.Where(e => e.Phase != CyclicStoryAttemptPhase.Confirmed));
    }

    [Fact]
    public void Default_off_selection_failures_precede_ledger_while_green_selection_requires_valid_ledger_and_nonblank_period()
    {
        AssertBlocked(CyclicStoryOrderAdmissionRules.Evaluate(null, Model(O(0)), null, null), "cyclic-story-policy-missing");
        AssertBlocked(CyclicStoryOrderAdmissionRules.Evaluate(new(false, true), Model(O(0)), null, null), "cyclic-story-submit-disabled");
        AssertBlocked(Decide(model: Model(O(0)) with { Phase = 1 }, ledger: null), "cyclic-story-phase-not-active");
        AssertBlocked(Decide(model: Model(O(0, ready: CyclicStoryFact.No)), ledger: null), "cyclic-story-no-eligible-order");
        AssertBlocked(Decide(model: Model(O(0)) with { ExpOrderNum = 4, ExpOrderMax = 4 }, ledger: null), "cyclic-story-experience-quota-exhausted");
        foreach (var bad in new CyclicStoryAttemptLedger?[] { null, new(default), Confirmed() with { Entries = ImmutableArray.Create(new CyclicStoryAttemptEntry(1, K(period: ""), CyclicStoryAttemptPhase.Confirmed)) } }) AssertBlocked(CyclicStoryOrderAdmissionRules.Evaluate(On, Model(O(0), O(1), O(2), O(3)), bad, " day key "), "cyclic-story-attempt-state-invalid");
        foreach (var period in new string?[] { null, "", "  ", "\t" }) AssertBlocked(Decide(period: period), "cyclic-story-admission-period-invalid");
        Assert.True(Decide(period: " day key ").Eligible); AssertBlocked(Decide(ledger: Confirmed()), "cyclic-story-admission-target-already-recorded");
        Assert.True(Decide(ledger: Confirmed(key: K(order: 8))).Eligible);
    }

    [Fact]
    public void Any_unresolved_attempt_blocks_everything_else_and_any_proposed_target_already_recorded_rejects_the_whole_plan()
    {
        var pending = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, 1, K(order: 8)).State; AssertBlocked(Decide(ledger: pending), "cyclic-story-attempt-unresolved-blocks");
        var unknown = Unknown(); AssertBlocked(Decide(ledger: unknown), "cyclic-story-attempt-unresolved-blocks"); Assert.True(Decide(ledger: CyclicStoryAttemptRules.ResolveUnknown(unknown, 1, CyclicStoryAttemptOutcome.Confirmed).State).Eligible);
        var rejected = BusinessRejected(); Assert.True(Decide(ledger: rejected).Eligible);
        var collides0 = Confirmed(key: K(order: 0)); AssertBlocked(Decide(ledger: collides0), "cyclic-story-admission-target-already-recorded");
        var collides2 = Confirmed(key: K(order: 2)); AssertBlocked(Decide(ledger: collides2), "cyclic-story-admission-target-already-recorded");
        AssertBlocked(Decide(ledger: SpecialConfirmedFor(order: 1)), "cyclic-story-admission-target-already-recorded");
        var pendingSame = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, 1, K(order: 1)).State; AssertBlocked(Decide(ledger: pendingSame), "cyclic-story-attempt-unresolved-blocks");
        var multiple = CyclicStoryAttemptRules.Reserve(Confirmed(key: K(order: 8)), 2, K(order: 1)).State; AssertBlocked(Decide(ledger: multiple), "cyclic-story-attempt-unresolved-blocks");
        Assert.Equal(new long[] { 0, 1, 2 }, Decide(ledger: Confirmed(key: K(order: 8))).Candidates.Select(c => c.OrderIdx));
    }

    [Fact]
    public void Highest_experience_selected_target_is_checked_independently_and_admission_does_not_reserve_or_mutate_ledger()
    {
        var bestModel = Model(O(3, exp: 50), O(7, exp: 100), O(2, exp: 100), O(8, exp: 999, remaining: 1), O(4, exp: null));
        var d = Decide(Highest, bestModel); Assert.True(d.Eligible); Assert.Equal("cyclic-story-admission-further-checks-candidates", d.Reason); var best = Assert.Single(d.Candidates); Assert.Equal(2, best.OrderIdx); Assert.Equal(100, best.EstimatedExperience);
        AssertBlocked(Decide(Highest, bestModel, Confirmed(key: K(order: 2))), "cyclic-story-admission-target-already-recorded");
        Assert.True(Decide(Highest, bestModel, Confirmed(key: K(order: 7))).Eligible);
        AssertBlocked(Decide(Highest, Model(O(3, exp: 50, remaining: 1), O(2, exp: 100, remaining: 1))), "cyclic-story-no-highest-experience-eligible-order");
        AssertBlocked(CyclicStoryOrderAdmissionRules.Evaluate(Highest, bestModel, null, null), "cyclic-story-attempt-state-invalid");
        var before = Confirmed(key: K(order: 8)); var snapshot = before.Entries; var admitted = Decide(ledger: before); Assert.True(admitted.Eligible); Assert.Equal(snapshot, before.Entries); Assert.Equal(3, admitted.Candidates.Length);
    }

    private static CyclicStoryAttemptLedger SpecialConfirmedFor(long order) { var key = K(order: order); var p = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, 5, key).State; var f = CyclicStoryAttemptRules.MarkInFlight(p, 5).State; return CyclicStoryAttemptRules.SettleInFlight(f, 5, CyclicStoryAttemptOutcome.Confirmed).State; }
}