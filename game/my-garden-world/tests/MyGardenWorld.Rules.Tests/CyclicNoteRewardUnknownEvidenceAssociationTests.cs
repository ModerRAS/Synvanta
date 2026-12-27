using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardUnknownEvidenceAssociationTests
{
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(long batch, params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, batch, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before(long batch = 99) => Model(batch, S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(long batch = 99) => Model(batch, S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11, long batch = 99, string? period = null) => new(batch, period ?? Period, task);
    private static CyclicNoteAttemptLedger Pending() => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 7, K()).State;
    private static CyclicNoteAttemptLedger InFlight() => CyclicNoteAttemptRules.MarkInFlight(Pending(), 7).State;
    private static CyclicNoteAttemptLedger Unknown() => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 7, CyclicNoteAttemptOutcome.Unknown).State;
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static void AssertNo(CyclicNoteRewardEvidenceAssessment a, string reason) { Assert.False(a.Confirmed); Assert.Equal(reason, a.Reason); }

    [Fact]
    public void Unknown_only_association_accepts_real_unknown_with_bound_positive_evidence_and_rejects_every_other_phase()
    {
        var unknown = Unknown(); var evidence = Evidence(); var raw = unknown.Entries; var accepted = CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence); Assert.True(accepted.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", accepted.Reason); Assert.Equal(raw, unknown.Entries); Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(unknown.Entries).Phase);
        Assert.True(CyclicNoteRewardClaimEvidenceRules.Evaluate(unknown, evidence).Confirmed);
        var inFlight = InFlight(); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(inFlight, evidence), "cyclic-note-evidence-attempt-not-unknown"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(Pending(), evidence), "cyclic-note-evidence-attempt-not-unknown");
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected }) AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(CyclicNoteAttemptRules.SettleInFlight(inFlight, 7, outcome).State, evidence), "cyclic-note-evidence-attempt-not-unknown");
        var abandoned = CyclicNoteAttemptRules.AbandonPending(Pending(), 7, true).State; AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(abandoned, evidence), "cyclic-note-evidence-attempt-not-unknown"); var resolved = CyclicNoteAttemptRules.ResolveUnknown(unknown, 7, CyclicNoteAttemptOutcome.Confirmed).State; AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(resolved, evidence), "cyclic-note-evidence-attempt-not-unknown");
        Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inFlight.Entries).Phase);
    }

    [Fact]
    public void Invalid_structural_inputs_missing_ids_wrong_key_components_and_unmet_thresholds_never_associate_or_confirm_unknown()
    {
        var evidence = Evidence(); var unknown = Unknown(); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(null, evidence), "cyclic-note-evidence-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(new(default), evidence), "cyclic-note-evidence-attempt-state-invalid");
        AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, null), "cyclic-note-evidence-bundle-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { AttemptId = 0 }), "cyclic-note-evidence-bundle-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { After = After(100) }), "cyclic-note-evidence-bundle-invalid");
        AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { AttemptId = 8 }), "cyclic-note-evidence-attempt-not-found"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Key = K(batch: 100), Before = Before(100), After = After(100) }), "cyclic-note-evidence-key-mismatch"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Key = K(period: "other-day") }), "cyclic-note-evidence-key-mismatch"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Key = K(task: 33) }), "cyclic-note-evidence-key-mismatch");
        AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { EvidenceIndependentOfClaim = false }), "cyclic-note-confirmation-evidence-not-independent"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { AttributionExclusiveToThisAttempt = false }), "cyclic-note-confirmation-attribution-unproven"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Before = Before() with { ServerTimeTrusted = false } }), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { After = After() with { NoNaturalProgressionOrOtherWritesConfirmed = false } }), "cyclic-note-confirmation-snapshot-not-trusted");
        AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { After = After() with { Slots = ImmutableArray.Create(S(11, claimed: CyclicNoteFact.Yes, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) } }), "cyclic-note-confirmation-completion-unconfirmed"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { After = Before() }), "cyclic-note-confirmation-claimed-state-unconfirmed"); AssertNo(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Before = After() }), "cyclic-note-confirmation-baseline-not-claimable");
        Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(unknown.Entries).Phase); Assert.True(CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(unknown, evidence with { Before = Before() with { SessionAndGuardAllows = false } }).Confirmed);
    }
}