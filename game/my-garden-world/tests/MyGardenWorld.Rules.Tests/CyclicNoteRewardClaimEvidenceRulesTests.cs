using System.Collections.Immutable;
using System.Reflection;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardClaimEvidenceRulesTests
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
    private static CyclicNoteRewardEvidenceAssessment Check(CyclicNoteAttemptLedger ledger, CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceRules.Evaluate(ledger, evidence);
    private static void AssertNo(CyclicNoteRewardEvidenceAssessment a, string reason) { Assert.False(a.Confirmed); Assert.Equal(reason, a.Reason); }

    [Fact]
    public void Structurally_bound_positive_evidence_confirms_actual_inflight_and_unknown_only_as_readonly_assessment()
    {
        var inFlight = InFlight(); var entries = inFlight.Entries; var evidence = Evidence();
        var positive = Check(inFlight, evidence); Assert.True(positive.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", positive.Reason); Assert.Equal(entries, inFlight.Entries); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inFlight.Entries).Phase);
        var unknown = Unknown(); var unknownPositive = Check(unknown, evidence); Assert.True(unknownPositive.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", unknownPositive.Reason); Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(unknown.Entries).Phase);
        var methods = typeof(CyclicNoteRewardClaimEvidenceRules).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly); var names = methods.Select(m => m.Name).Order().ToArray(); Assert.Equal(3, names.Length); Assert.Equal("Evaluate", names[0]); Assert.Equal("EvaluateConfirmed", names[1]); Assert.Equal("EvaluateUnknown", names[2]);
    }

    [Fact]
    public void Invalid_bundles_missing_attempts_wrong_key_components_and_nonawaiting_phases_never_confirm()
    {
        var evidence = Evidence(); AssertNo(CyclicNoteRewardClaimEvidenceRules.Evaluate(null, evidence), "cyclic-note-evidence-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimEvidenceRules.Evaluate(new(default), evidence), "cyclic-note-evidence-attempt-state-invalid");
        var inflight = InFlight(); AssertNo(CyclicNoteRewardClaimEvidenceRules.Evaluate(inflight, null), "cyclic-note-evidence-bundle-invalid"); AssertNo(Check(inflight, evidence with { AttemptId = 0 }), "cyclic-note-evidence-bundle-invalid"); AssertNo(Check(inflight, evidence with { Before = Before(100) }), "cyclic-note-evidence-bundle-invalid"); AssertNo(Check(inflight, evidence with { Key = new(99, "", 11) }), "cyclic-note-evidence-bundle-invalid");
        AssertNo(Check(inflight, evidence with { AttemptId = 8 }), "cyclic-note-evidence-attempt-not-found");
        AssertNo(Check(inflight, evidence with { Key = K(batch: 100), Before = Before(100), After = After(100) }), "cyclic-note-evidence-key-mismatch"); AssertNo(Check(inflight, evidence with { Key = K(period: "other-day") }), "cyclic-note-evidence-key-mismatch"); AssertNo(Check(inflight, evidence with { Key = K(task: 33) }), "cyclic-note-evidence-key-mismatch");
        AssertNo(Check(CyclicNoteAttemptLedger.Empty, evidence), "cyclic-note-evidence-attempt-not-found"); AssertNo(Check(Pending(), evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation");
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected }) { var terminal = CyclicNoteAttemptRules.SettleInFlight(inflight, 7, outcome).State; AssertNo(Check(terminal, evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation"); }
        var abandoned = CyclicNoteAttemptRules.AbandonPending(Pending(), 7, true).State; AssertNo(Check(abandoned, evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation"); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inflight.Entries).Phase);
    }

    [Fact]
    public void Evidence_attestation_flags_and_trustworthy_target_transition_thresholds_are_not_relaxed_by_bundle_binding()
    {
        var inflight = InFlight(); var evidence = Evidence();
        AssertNo(Check(inflight, evidence with { EvidenceIndependentOfClaim = false }), "cyclic-note-confirmation-evidence-not-independent"); AssertNo(Check(inflight, evidence with { AttributionExclusiveToThisAttempt = false }), "cyclic-note-confirmation-attribution-unproven");
        AssertNo(Check(inflight, evidence with { After = After() with { AuthoritativeSnapshotConfirmed = false } }), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(Check(inflight, evidence with { After = After() with { NoNaturalProgressionOrOtherWritesConfirmed = false } }), "cyclic-note-confirmation-snapshot-not-trusted");
        AssertNo(Check(inflight, evidence with { After = After() with { Slots = ImmutableArray.Create(S(11, claimed: CyclicNoteFact.Yes, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) } }), "cyclic-note-confirmation-completion-unconfirmed"); AssertNo(Check(inflight, evidence with { After = Before() }), "cyclic-note-confirmation-claimed-state-unconfirmed");
        Assert.True(Check(inflight, evidence with { Before = Before() with { SessionAndGuardAllows = false } }).Confirmed); Assert.True(Check(inflight, evidence with { After = After() with { SessionAndGuardAllows = false } }).Confirmed); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inflight.Entries).Phase);
    }
}