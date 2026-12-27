using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardConfirmedEvidenceAssociationTests
{
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(long batch, params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, batch, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before(long batch = 99) => Model(batch, S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(long batch = 99) => Model(batch, S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11, long batch = 99, string? period = null) => new(batch, period ?? Period, task);
    private static CyclicNoteAttemptLedger Pending() => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 7, K()).State;
    private static CyclicNoteAttemptLedger InFlight() => CyclicNoteAttemptRules.MarkInFlight(Pending(), 7).State;
    private static CyclicNoteAttemptLedger Confirmed() => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 7, CyclicNoteAttemptOutcome.Confirmed).State;
    private static CyclicNoteAttemptLedger Unknown() => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 7, CyclicNoteAttemptOutcome.Unknown).State;
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static CyclicNoteRewardEvidenceAssessment Check(CyclicNoteAttemptLedger ledger, CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceRules.EvaluateConfirmed(ledger, evidence);
    private static void AssertNo(CyclicNoteRewardEvidenceAssessment a, string reason) { Assert.False(a.Confirmed); Assert.Equal(reason, a.Reason); }

    [Fact]
    public void Confirmed_only_association_accepts_qualified_bound_bundle_without_rewinding_and_refuses_all_other_phases()
    {
        var confirmed = Confirmed(); var evidence = Evidence(); var raw = confirmed.Entries; var accepted = Check(confirmed, evidence); Assert.True(accepted.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", accepted.Reason); Assert.Equal(raw, confirmed.Entries); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Entries).Phase);
        AssertNo(CyclicNoteRewardClaimEvidenceRules.Evaluate(confirmed, evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation");
        AssertNo(Check(InFlight(), evidence), "cyclic-note-evidence-attempt-not-confirmed"); AssertNo(Check(Unknown(), evidence), "cyclic-note-evidence-attempt-not-confirmed"); AssertNo(Check(Pending(), evidence), "cyclic-note-evidence-attempt-not-confirmed");
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.BusinessRejected }) AssertNo(Check(CyclicNoteAttemptRules.SettleInFlight(InFlight(), 7, outcome).State, evidence), "cyclic-note-evidence-attempt-not-confirmed");
        var abandoned = CyclicNoteAttemptRules.AbandonPending(Pending(), 7, true).State; AssertNo(Check(abandoned, evidence), "cyclic-note-evidence-attempt-not-confirmed");
        AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateConfirmed(null, evidence), "cyclic-note-evidence-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateConfirmed(new(default), evidence), "cyclic-note-evidence-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateConfirmed(confirmed, null), "cyclic-note-evidence-bundle-invalid");
        AssertNo(Check(confirmed, evidence with { AttemptId = 8 }), "cyclic-note-evidence-attempt-not-found"); AssertNo(Check(CyclicNoteAttemptLedger.Empty, evidence), "cyclic-note-evidence-attempt-not-found"); AssertNo(Check(confirmed, evidence with { Key = K(period: "other-day") }), "cyclic-note-evidence-key-mismatch"); AssertNo(Check(confirmed, evidence with { Key = K(batch: 100), Before = Before(100), After = After(100) }), "cyclic-note-evidence-key-mismatch");
    }

    [Fact]
    public void Confirmed_association_requires_the_same_positive_evidence_thresholds_but_never_changes_the_confirmed_entry()
    {
        var confirmed = Confirmed(); var evidence = Evidence(); var raw = confirmed.Entries;
        AssertNo(Check(confirmed, evidence with { EvidenceIndependentOfClaim = false }), "cyclic-note-confirmation-evidence-not-independent"); AssertNo(Check(confirmed, evidence with { AttributionExclusiveToThisAttempt = false }), "cyclic-note-confirmation-attribution-unproven"); AssertNo(Check(confirmed, evidence with { Before = Before() with { AuthoritativeSnapshotConfirmed = false } }), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(Check(confirmed, evidence with { After = After() with { NoNaturalProgressionOrOtherWritesConfirmed = false } }), "cyclic-note-confirmation-snapshot-not-trusted");
        AssertNo(Check(confirmed, evidence with { After = After() with { Slots = ImmutableArray.Create(S(11, claimed: CyclicNoteFact.Yes, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) } }), "cyclic-note-confirmation-completion-unconfirmed"); AssertNo(Check(confirmed, evidence with { After = Before() }), "cyclic-note-confirmation-claimed-state-unconfirmed"); AssertNo(Check(confirmed, evidence with { Before = After() }), "cyclic-note-confirmation-baseline-not-claimable"); AssertNo(Check(confirmed, evidence with { AttemptId = 0 }), "cyclic-note-evidence-bundle-invalid");
        Assert.Equal(raw, confirmed.Entries); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Entries).Phase); Assert.True(Check(confirmed, evidence with { Before = Before() with { SessionAndGuardAllows = false } }).Confirmed); Assert.True(Check(confirmed, evidence with { After = After() with { SessionAndGuardAllows = false } }).Confirmed); Assert.Equal(raw, confirmed.Entries);
    }
}