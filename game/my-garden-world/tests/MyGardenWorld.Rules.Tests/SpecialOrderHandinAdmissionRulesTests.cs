using System.Collections.Immutable;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderHandinAdmissionRulesTests
{
    private static readonly SpecialOrderSubmissionPolicy On = new(true);
    private static SpecialOrderSubmissionEvidence Ready(SpecialOrderKind kind = SpecialOrderKind.Satin) => new(kind, true, PalaceOrderFact.Yes, PalaceOrderFact.Yes, PalaceOrderFact.No, 20, 20, false, true, true, false);
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static SpecialOrderHandinAttemptLedger Empty => SpecialOrderHandinAttemptLedger.Empty;
    private static SpecialOrderHandinAttemptLedger Pending(long id = 1, SpecialOrderKind kind = SpecialOrderKind.Satin, long npc = 1) => SpecialOrderHandinAttemptRules.Reserve(Empty, id, kind, Fp(npc)).State;
    private static SpecialOrderHandinAttemptLedger Confirmed(long id = 1, SpecialOrderKind kind = SpecialOrderKind.Satin, long npc = 1)
    {
        var pending = Pending(id, kind, npc);
        var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(pending, id).State;
        return SpecialOrderHandinAttemptRules.SettleInFlight(inFlight, id, SpecialOrderHandinOutcome.Confirmed).State;
    }
    private static SpecialOrderHandinAttemptLedger Unknown(long id = 1, SpecialOrderKind kind = SpecialOrderKind.Satin, long npc = 1)
    {
        var pending = Pending(id, kind, npc);
        var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(pending, id).State;
        return SpecialOrderHandinAttemptRules.SettleInFlight(inFlight, id, SpecialOrderHandinOutcome.Unknown).State;
    }
    private static SpecialOrderHandinAdmissionDecision Decide(SpecialOrderSubmissionEvidence? evidence = null, SpecialOrderHandinAttemptLedger? ledger = null, SpecialOrderStockFreeze? freeze = null, SpecialOrderFingerprint? current = null, long? inventory = null, SpecialOrderSharedBoardFacts? board = null, SpecialOrderSubmissionPolicy? policy = null) => SpecialOrderHandinAdmissionRules.Evaluate(policy ?? On, evidence ?? Ready(), freeze, current ?? Fp(), inventory, board ?? new SpecialOrderSharedBoardFacts(0, 0, 0, 0, 0), ledger);

    [Fact]
    public void Empty_and_unrelated_terminal_ledgers_admit_only_candidate_but_same_kind_and_fingerprint_is_never_admitted_again()
    {
        var empty = Decide(ledger: Empty); Assert.True(empty.Eligible); Assert.Equal("special-handin-admission-further-checks-candidate", empty.Reason);
        Assert.False(Decide(ledger: Confirmed()).Eligible); Assert.True(Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: Confirmed()).Eligible); Assert.True(Decide(ledger: Confirmed(npc: 2)).Eligible); Assert.True(Decide(evidence: Ready(), ledger: Confirmed(id: 8, kind: SpecialOrderKind.Decorate, npc: 1)).Eligible);
        Assert.Equal("special-handin-attempt-order-already-recorded", Decide(ledger: Confirmed()).Reason);
        foreach (var kind in new[] { SpecialOrderKind.Satin, SpecialOrderKind.Decorate })
        {
            var identity = Confirmed(id: 4, kind: kind);
            Assert.Equal("special-handin-attempt-order-already-recorded", Decide(evidence: Ready(kind), ledger: identity).Reason);
            Assert.Equal("special-handin-attempt-order-already-recorded", Decide(evidence: Ready(kind), ledger: Unknown(id: 4, kind: kind)).Reason);
        }
        var safeRejected = SpecialOrderHandinAttemptRules.SettleInFlight(SpecialOrderHandinAttemptRules.MarkInFlight(Pending(id: 9), 9).State, 9, SpecialOrderHandinOutcome.BusinessRejected).State;
        Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, safeRejected.Entries.Single().Phase);
        Assert.Equal("special-handin-attempt-order-already-recorded", Decide(ledger: safeRejected).Reason);
    }

    [Fact]
    public void Any_unresolved_attempt_globally_blocks_other_candidate_until_explicit_resolution_and_invalid_ledgers_fail_closed()
    {
        var pending = Pending(); Assert.Equal("special-handin-attempt-unresolved-blocks", Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: pending).Reason);
        Assert.Equal("special-handin-attempt-unresolved-blocks", Decide(evidence: Ready(), ledger: Pending(npc: 9)).Reason);
        var pendingOtherKind = Pending(kind: SpecialOrderKind.Decorate, npc: 9); Assert.Equal("special-handin-attempt-unresolved-blocks", Decide(ledger: pendingOtherKind).Reason);
        var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(pending, 1).State; Assert.Equal("special-handin-attempt-unresolved-blocks", Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: inFlight).Reason);
        var unknown = Unknown(); Assert.Equal("special-handin-attempt-unresolved-blocks", Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: unknown).Reason);
        var resolved = SpecialOrderHandinAttemptRules.ResolveUnknown(unknown, 1, SpecialOrderHandinOutcome.BusinessRejected).State; Assert.True(Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: resolved).Eligible); Assert.Equal("special-handin-attempt-order-already-recorded", Decide(ledger: resolved).Reason);
        var invalidEntry = new SpecialOrderHandinAttemptLedger(ImmutableArray.Create(new SpecialOrderHandinAttemptEntry(0, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed)));
        foreach (var bad in new SpecialOrderHandinAttemptLedger?[] { null, new(default), invalidEntry })
        { var d = Decide(evidence: Ready(SpecialOrderKind.Decorate), ledger: bad); Assert.False(d.Eligible); Assert.Equal("special-handin-attempt-state-invalid", d.Reason); }
    }

    [Fact]
    public void Existing_eligibility_freeze_and_board_reasons_keep_precedence_and_green_admission_still_does_not_reserve_or_send()
    {
        Assert.Equal("special-order-submission-disabled", SpecialOrderHandinAdmissionRules.Evaluate(new(), Ready(), null, null, null, null, null).Reason);
        Assert.Equal("special-order-video-or-unknown-not-handin-eligible", Decide(evidence: Ready() with { IsVideo = PalaceOrderFact.Unknown }, ledger: null).Reason);
        Assert.Equal("special-order-pending-blocks", Decide(evidence: Ready() with { PendingBlocks = true }, ledger: unknownLedger()).Reason);
        var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(Fp(), 10, 3); Assert.Equal("special-handin-attempt-state-invalid", Decide(freeze: freeze, current: Fp(npc: 9), inventory: 999, ledger: null).Reason);
        Assert.True(Decide(freeze: freeze, current: Fp(npc: 9), inventory: 999, ledger: Empty).Eligible);
        Assert.Equal("special-stock-inventory-not-above-error", Decide(freeze: freeze, current: Fp(), inventory: 3, ledger: null).Reason);
        var boardFacts = new SpecialOrderSharedBoardFacts(49, 0, 0, 0, 0); Assert.Equal("shared-board-stop-point", Decide(board: boardFacts, ledger: null).Reason);
        Assert.Equal("satin-daily-limit-reached", Decide(board: new SpecialOrderSharedBoardFacts(0, 0, 0, 120, 0), ledger: null).Reason);
        var admitted = Decide(ledger: Empty); Assert.True(admitted.Eligible); Assert.Empty(Empty.Entries); Assert.NotEqual("special-handin-attempt-reserved-in-memory", admitted.Reason);
        var missingFingerprint = SpecialOrderHandinAdmissionRules.Evaluate(On, Ready(), null, null, null, new SpecialOrderSharedBoardFacts(0, 0, 0, 0, 0), Empty); Assert.False(missingFingerprint.Eligible); Assert.Equal("special-handin-admission-fingerprint-invalid", missingFingerprint.Reason);
        var badFingerprint = SpecialOrderHandinAdmissionRules.Evaluate(On, Ready(), null, Fp() with { NpcId = 0 }, null, new SpecialOrderSharedBoardFacts(0, 0, 0, 0, 0), Empty); Assert.False(badFingerprint.Eligible); Assert.Equal("special-handin-admission-fingerprint-invalid", badFingerprint.Reason);
    }

    private static SpecialOrderHandinAttemptLedger unknownLedger() => Unknown(npc: 55);
}