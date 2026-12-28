using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicStoryReceiptConfirmationTests
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const string PeriodKey = "period-1";

    private static CyclicStoryAttemptLedger LedgerWith(CyclicStoryAttemptPhase phase) => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), phase)));

    private static VerificationResult BoundConfirmedResult(string receiptId, CyclicStoryAttemptLedger receiptLedger)
    {
        var observationId = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", BatchId, PeriodKey, OrderIdx, receiptId, CyclicStoryAttemptCodec.Serialize(receiptLedger));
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
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), BoundConfirmedResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Bound_confirmed_granted_receipt_adopts_legal_unknown_confirmation()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-2", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.Unknown), BoundConfirmedResult("receipt-2", confirmed), receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_confirmed_current_is_already_adopted()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicStoryReceiptConfirmation.Evaluate(confirmed, BoundConfirmedResult("receipt-3", confirmed), receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Non_confirmed_or_unbound_results_are_rejected()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-4", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), FailedResult(), receipt, BatchId, PeriodKey, OrderIdx, out var failed));
        Assert.Null(failed);
        var unbound = new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
            [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "authoritative receipt", [ObservationId.New()])]);
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), unbound, receipt, BatchId, PeriodKey, OrderIdx, out var noProof));
        Assert.Null(noProof);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_is_rejected()
    {
        var rejected = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", "receipt-5", CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), FailedResult(), rejected, BatchId, PeriodKey, OrderIdx, out var a));
        Assert.Null(a);
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var wrongTarget = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 99, "granted", "receipt-6", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), BoundConfirmedResult("receipt-6", confirmed), wrongTarget, BatchId, PeriodKey, OrderIdx, out var b));
        Assert.Null(b);
    }
}