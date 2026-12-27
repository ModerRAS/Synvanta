using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteUnknownRewardConfirmationRulesTests
{
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(CyclicNoteFact claimed = CyclicNoteFact.Yes, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => Model(S(11, claimed, done, ready), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteAttemptLedger InFlight() => CyclicNoteAttemptRules.MarkInFlight(CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K()).State, 1).State;
    private static CyclicNoteAttemptLedger Unknown() => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 1, CyclicNoteAttemptOutcome.Unknown).State;
    private static CyclicNoteRewardConfirmationDecision Resilient(CyclicNoteAttemptLedger? ledger = null, long id = 1, CyclicNoteRewardReadModel? before = null, CyclicNoteRewardReadModel? after = null, bool independent = true, bool exclusive = true) => CyclicNoteRewardConfirmationRules.EvaluateUnknown(ledger ?? Unknown(), id, before ?? Before(), after ?? After(), independent, exclusive);
    private static void AssertNo(CyclicNoteRewardConfirmationDecision d, string reason) { Assert.False(d.Confirmed); Assert.Equal(reason, d.Reason); }

    [Fact]
    public void Unknown_only_evaluator_confirms_actual_unknown_evidence_without_broadening_inflight_or_terminal_semantics()
    {
        var unknown = Unknown(); var inflight = InFlight(); var before = Before(); var after = After(); var entries = unknown.Entries;
        var positive = CyclicNoteRewardConfirmationRules.EvaluateUnknown(unknown, 1, before, after, true, true); Assert.True(positive.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", positive.Reason);
        Assert.Equal(entries, unknown.Entries); Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(unknown.Entries).Phase);
        AssertNo(CyclicNoteRewardConfirmationRules.Evaluate(unknown, 1, before, after, true, true), "cyclic-note-confirmation-attempt-not-inflight");
        AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(inflight, 1, before, after, true, true), "cyclic-note-confirmation-attempt-not-unknown");
        Assert.True(CyclicNoteRewardConfirmationRules.Evaluate(inflight, 1, before, after, true, true).Confirmed);
        var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K()).State; AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(pending, 1, before, after, true, true), "cyclic-note-confirmation-attempt-not-unknown");
        AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.Confirmed).State, 1, before, after, true, true), "cyclic-note-confirmation-attempt-not-unknown");
        AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(CyclicNoteAttemptRules.ResolveUnknown(unknown, 1, CyclicNoteAttemptOutcome.BusinessRejected).State, 1, before, after, true, true), "cyclic-note-confirmation-attempt-not-unknown");
        AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(null, 1, before, after, true, true), "cyclic-note-confirmation-attempt-state-invalid"); AssertNo(Resilient(id: 99), "cyclic-note-confirmation-attempt-not-found");
    }

    [Fact]
    public void Unknown_evaluation_applies_the_same_independent_evidence_exclusive_attribution_and_claim_transition_thresholds()
    {
        var unknown = Unknown(); var before = Before(); var after = After();
        AssertNo(Resilient(unknown, before: before, after: after, independent: false), "cyclic-note-confirmation-evidence-not-independent"); AssertNo(Resilient(unknown, before: before, after: after, exclusive: false), "cyclic-note-confirmation-attribution-unproven");
        AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(unknown, 1, null, after, true, true), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(CyclicNoteRewardConfirmationRules.EvaluateUnknown(unknown, 1, before, null, true, true), "cyclic-note-confirmation-snapshot-not-trusted");
        AssertNo(Resilient(unknown, before: before with { NoNaturalProgressionOrOtherWritesConfirmed = false }), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(Resilient(unknown, before: before, after: after with { AuthoritativeSnapshotConfirmed = false }), "cyclic-note-confirmation-snapshot-not-trusted");
        AssertNo(Resilient(unknown, before: before with { BatchId = 100 }), "cyclic-note-confirmation-batch-mismatch"); AssertNo(Resilient(unknown, before: before, after: after with { BatchId = 100 }), "cyclic-note-confirmation-batch-mismatch");
        AssertNo(Resilient(unknown, before: After()), "cyclic-note-confirmation-baseline-not-claimable"); AssertNo(Resilient(unknown, after: After(done: CyclicNoteFact.No)), "cyclic-note-confirmation-completion-unconfirmed"); AssertNo(Resilient(unknown, after: After(claimed: CyclicNoteFact.No)), "cyclic-note-confirmation-claimed-state-unconfirmed");
        var targetMissing = Model(S(22, done: CyclicNoteFact.No), S(33), S(44)); AssertNo(Resilient(unknown, before: targetMissing), "cyclic-note-confirmation-target-missing");
        Assert.True(Resilient(unknown, before: before, after: After(ready: CyclicNoteFact.Unknown)).Confirmed); Assert.True(CyclicNoteRewardConfirmationRules.EvaluateUnknown(unknown, 1, before with { SessionAndGuardAllows = false }, after, true, true).Confirmed);
        Assert.Equal(unknown.Entries, Unknown().Entries);
    }
}