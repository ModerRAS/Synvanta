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

    private static CyclicStoryAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed)));

    private static VerificationResult ConfirmedResult() => new(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "authoritative receipt", [ObservationId.New()])]);

    private static VerificationResult FailedResult() => new(VerificationVerdict.Failed, EffectObservation.NotObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeRejection, "authoritative rejection", [ObservationId.New()])]);

    [Fact]
    public void Confirmed_granted_receipt_adopts_receipt_ledger()
    {
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(CyclicStoryAttemptLedger.Empty, ConfirmedResult(), receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(ChangedLedger(), adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_current_is_already_adopted()
    {
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-2", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicStoryReceiptConfirmation.Evaluate(ChangedLedger(), ConfirmedResult(), receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(ChangedLedger(), adopted);
    }

    [Fact]
    public void Non_confirmed_or_non_authoritative_results_are_rejected()
    {
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(CyclicStoryAttemptLedger.Empty, FailedResult(), receipt, BatchId, PeriodKey, OrderIdx, out var failed));
        Assert.Null(failed);
        var unproven = new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.Unproven, [], [], [], []);
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(CyclicStoryAttemptLedger.Empty, unproven, receipt, BatchId, PeriodKey, OrderIdx, out var noProof));
        Assert.Null(noProof);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_is_rejected()
    {
        var rejected = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", "receipt-4", CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(CyclicStoryAttemptLedger.Empty, ConfirmedResult(), rejected, BatchId, PeriodKey, OrderIdx, out var a));
        Assert.Null(a);
        var wrongTarget = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 99, "granted", "receipt-5", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(CyclicStoryAttemptLedger.Empty, ConfirmedResult(), wrongTarget, BatchId, PeriodKey, OrderIdx, out var b));
        Assert.Null(b);
    }
}
