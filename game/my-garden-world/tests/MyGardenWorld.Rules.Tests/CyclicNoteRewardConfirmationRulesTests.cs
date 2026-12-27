using System.Collections.Immutable;
using System.Reflection;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardConfirmationRulesTests
{
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(CyclicNoteFact claimed = CyclicNoteFact.Yes, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => Model(S(11, claimed, done, ready), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptLedger InFlight(long id = 1) { var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, K()); var started = CyclicNoteAttemptRules.MarkInFlight(pending.State, id); return started.State; }
    private static CyclicNoteRewardConfirmationDecision Check(CyclicNoteAttemptLedger? ledger = null, long id = 1, CyclicNoteRewardReadModel? before = null, CyclicNoteRewardReadModel? after = null, bool independent = true, bool exclusive = true) => CyclicNoteRewardConfirmationRules.Evaluate(ledger ?? InFlight(), id, before ?? Before(), after ?? After(), independent, exclusive);
    private static void AssertNo(CyclicNoteRewardConfirmationDecision d, string reason) { Assert.False(d.Confirmed); Assert.Equal(reason, d.Reason); }
    private static CyclicNoteRewardReadModel[] InvalidVariants(CyclicNoteRewardReadModel valid) => [
        valid with { ActivityExists = false }, valid with { ActivityType = 4003 }, valid with { Phase = 3 }, valid with { BatchId = null }, valid with { BatchId = 0 },
        valid with { ServerTimeTrusted = false }, valid with { AuthoritativeSnapshotConfirmed = false }, valid with { NoNaturalProgressionOrOtherWritesConfirmed = false }, valid with { RecvMapReadable = false },
        valid with { Slots = ImmutableArray.Create(S(11)) }, valid with { Slots = ImmutableArray.Create(S(11), S(11), S(33)) },
        valid with { Slots = ImmutableArray.Create(S(11), S(22), new CyclicNoteTaskSlot(33, (CyclicNoteFact)99, CyclicNoteFact.Yes, CyclicNoteFact.No)) },
    ];

    [Fact]
    public void Inflight_target_confirms_only_after_trusted_claimable_baseline_and_completed_already_claimed_transition()
    {
        var ledger = InFlight(); var before = Before(); var after = After(); var snapshot = ledger.Entries;
        var yes = Check(ledger, before: before, after: after); Assert.True(yes.Confirmed); Assert.Equal("cyclic-note-confirmation-evidence-observed", yes.Reason);
        Assert.Equal(snapshot, ledger.Entries); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(ledger.Entries).Phase);
        Assert.True(Check(ledger, after: After(ready: CyclicNoteFact.No)).Confirmed); Assert.True(Check(ledger, after: After(ready: CyclicNoteFact.Unknown)).Confirmed);
        var unrelatedChange = Model(S(22), S(33, claimed: CyclicNoteFact.Yes), S(11, CyclicNoteFact.Yes, ready: CyclicNoteFact.No)); Assert.True(Check(ledger, before: before, after: unrelatedChange).Confirmed);
        Assert.False(Check(ledger, after: After(claimed: CyclicNoteFact.No)).Confirmed); Assert.False(Check(ledger, after: After(claimed: CyclicNoteFact.Unknown)).Confirmed);
    }

    [Fact]
    public void Confirmation_requires_valid_ledger_and_inflight_attempt_and_never_promotes_other_phases()
    {
        var before = Before(); var after = After(); AssertNo(CyclicNoteRewardConfirmationRules.Evaluate(null, 1, before, after, true, true), "cyclic-note-confirmation-attempt-state-invalid");
        AssertNo(CyclicNoteRewardConfirmationRules.Evaluate(new(default), 1, before, after, true, true), "cyclic-note-confirmation-attempt-state-invalid");
        var bad = new CyclicNoteAttemptLedger(ImmutableArray.Create(new CyclicNoteAttemptEntry(1, new(99, Period, 0), CyclicNoteAttemptPhase.InFlight))); AssertNo(Check(bad), "cyclic-note-confirmation-attempt-state-invalid");
        AssertNo(Check(CyclicNoteAttemptLedger.Empty), "cyclic-note-confirmation-attempt-not-found"); AssertNo(Check(id: 99), "cyclic-note-confirmation-attempt-not-found");
        var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K()).State; AssertNo(Check(pending), "cyclic-note-confirmation-attempt-not-inflight");
        var inflight = InFlight(); var confirmed = CyclicNoteAttemptRules.SettleInFlight(inflight, 1, CyclicNoteAttemptOutcome.Confirmed).State; AssertNo(Check(confirmed), "cyclic-note-confirmation-attempt-not-inflight");
        var unknown = CyclicNoteAttemptRules.SettleInFlight(inflight, 1, CyclicNoteAttemptOutcome.Unknown).State; AssertNo(Check(unknown), "cyclic-note-confirmation-attempt-not-inflight");
        var rejected = CyclicNoteAttemptRules.SettleInFlight(inflight, 1, CyclicNoteAttemptOutcome.BusinessRejected).State; AssertNo(Check(rejected), "cyclic-note-confirmation-attempt-not-inflight");
        AssertNo(Check(inflight, id: 0), "cyclic-note-confirmation-attempt-not-found"); Assert.Equal(inflight.Entries, InFlight().Entries);
    }

    [Fact]
    public void Independent_evidence_exclusive_attribution_and_trustworthy_matching_snapshots_are_all_required()
    {
        var ledger = InFlight(); var before = Before(); var after = After();
        AssertNo(Check(ledger, before: before, after: after, independent: false), "cyclic-note-confirmation-evidence-not-independent");
        AssertNo(Check(ledger, before: before, after: after, exclusive: false), "cyclic-note-confirmation-attribution-unproven");
        AssertNo(CyclicNoteRewardConfirmationRules.Evaluate(ledger, 1, null, after, true, true), "cyclic-note-confirmation-snapshot-not-trusted"); AssertNo(CyclicNoteRewardConfirmationRules.Evaluate(ledger, 1, before, null, true, true), "cyclic-note-confirmation-snapshot-not-trusted");
        foreach (var bad in InvalidVariants(before)) AssertNo(Check(ledger, before: bad, after: after), "cyclic-note-confirmation-snapshot-not-trusted");
        foreach (var bad in InvalidVariants(after)) AssertNo(Check(ledger, before: before, after: bad), "cyclic-note-confirmation-snapshot-not-trusted");
        var otherBatch = before with { BatchId = 100 }; AssertNo(Check(ledger, before: otherBatch, after: after), "cyclic-note-confirmation-batch-mismatch"); AssertNo(Check(ledger, before: before, after: after with { BatchId = 100 }), "cyclic-note-confirmation-batch-mismatch");
        Assert.True(Check(ledger, before: before with { SessionAndGuardAllows = false }, after: after with { SessionAndGuardAllows = false }).Confirmed);
    }

    [Fact]
    public void Missing_baseline_or_target_and_unfinished_after_state_never_confirm_and_rule_is_pure_without_rejection_or_send_methods()
    {
        var ledger = InFlight(); var before = Before(); var after = After();
        foreach (var bad in new[] { before with { Slots = ImmutableArray.Create(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33)) }, before with { Slots = ImmutableArray.Create(S(11, done: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) }, before with { Slots = ImmutableArray.Create(S(11, ready: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) }, before with { Slots = ImmutableArray.Create(S(22, done: CyclicNoteFact.No), S(33), S(44)) } }) AssertNo(Check(ledger, before: bad, after: after), bad.Slots.Any(s => s.TaskId == 11) ? "cyclic-note-confirmation-baseline-not-claimable" : "cyclic-note-confirmation-target-missing");
        AssertNo(Check(ledger, before: before, after: after with { Slots = ImmutableArray.Create(S(22, done: CyclicNoteFact.No), S(33), S(44)) }), "cyclic-note-confirmation-target-missing");
        AssertNo(Check(ledger, after: After(claimed: CyclicNoteFact.No)), "cyclic-note-confirmation-claimed-state-unconfirmed"); AssertNo(Check(ledger, after: After(claimed: CyclicNoteFact.Unknown)), "cyclic-note-confirmation-claimed-state-unconfirmed");
        AssertNo(Check(ledger, after: After(done: CyclicNoteFact.No)), "cyclic-note-confirmation-completion-unconfirmed"); AssertNo(Check(ledger, after: After(done: CyclicNoteFact.Unknown)), "cyclic-note-confirmation-completion-unconfirmed");
        var unchanged = Check(ledger, after: Before()); AssertNo(unchanged, "cyclic-note-confirmation-claimed-state-unconfirmed"); Assert.Equal(ledger, InFlight());
        var methods = typeof(CyclicNoteRewardConfirmationRules).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly); var names = methods.Select(m => m.Name).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Equal("Evaluate", names[0]); Assert.Equal("EvaluateUnknown", names[1]);
        Assert.DoesNotContain("Send", string.Concat(methods.Select(m => m.Name)), StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Settle", string.Concat(methods.Select(m => m.Name)), StringComparison.OrdinalIgnoreCase);
        var properties = typeof(CyclicNoteRewardConfirmationDecision).GetProperties(); Assert.Equal(2, properties.Length); Assert.Equal("Confirmed", properties[0].Name); Assert.Equal("Reason", properties[1].Name);
    }
}