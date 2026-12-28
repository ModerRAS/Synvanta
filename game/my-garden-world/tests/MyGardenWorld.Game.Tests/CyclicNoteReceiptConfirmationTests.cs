using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteReceiptConfirmationTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";

    private static CyclicNoteAttemptLedger LedgerWith(CyclicNoteAttemptPhase phase) => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), phase)));

    private static VerificationResult BoundConfirmedResult(string receiptId, CyclicNoteAttemptLedger receiptLedger)
    {
        var observationId = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, TaskId, receiptId, CyclicNoteAttemptCodec.Serialize(receiptLedger));
        return new(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
            CausalityAssessment.ProvenByAuthoritativeLink, [], [], [observationId],
            [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, binding, [observationId])]);
    }

    private static VerificationResult FailedResult() => new(VerificationVerdict.Failed, EffectObservation.NotObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeRejection, "authoritative rejection", [ObservationId.New()])]);

    [Fact]
    public void Bound_confirmed_granted_receipt_adopts_legal_inflight_confirmation()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), BoundConfirmedResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Bound_confirmed_granted_receipt_adopts_legal_unknown_confirmation()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-2", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.Unknown), BoundConfirmedResult("receipt-2", confirmed), receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_confirmed_current_is_already_adopted()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-3", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicNoteReceiptConfirmation.Evaluate(confirmed, BoundConfirmedResult("receipt-3", confirmed), receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Non_confirmed_or_unbound_results_are_rejected()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-4", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), FailedResult(), receipt, BatchId, PeriodKey, TaskId, out var failed));
        Assert.Null(failed);
        var unbound = new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
            [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "authoritative receipt", [ObservationId.New()])]);
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), unbound, receipt, BatchId, PeriodKey, TaskId, out var noProof));
        Assert.Null(noProof);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_is_rejected()
    {
        var rejected = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "rejected", "receipt-5", CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), FailedResult(), rejected, BatchId, PeriodKey, TaskId, out var a));
        Assert.Null(a);
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var wrongTarget = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 999, "granted", "receipt-6", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), BoundConfirmedResult("receipt-6", confirmed), wrongTarget, BatchId, PeriodKey, TaskId, out var b));
        Assert.Null(b);
    }
}