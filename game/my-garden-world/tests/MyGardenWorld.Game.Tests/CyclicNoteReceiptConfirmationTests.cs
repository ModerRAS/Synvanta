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

    private static CyclicNoteAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));

    private static VerificationResult ConfirmedResult() => new(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "authoritative receipt", [ObservationId.New()])]);

    private static VerificationResult FailedResult() => new(VerificationVerdict.Failed, EffectObservation.NotObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeRejection, "authoritative rejection", [ObservationId.New()])]);

    [Fact]
    public void Confirmed_granted_receipt_adopts_receipt_ledger()
    {
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicNoteReceiptConfirmation.Evaluate(CyclicNoteAttemptLedger.Empty, ConfirmedResult(), receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(ChangedLedger(), adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_current_is_already_adopted()
    {
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-2", CyclicNoteAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicNoteReceiptConfirmation.Evaluate(ChangedLedger(), ConfirmedResult(), receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(ChangedLedger(), adopted);
    }

    [Fact]
    public void Non_confirmed_or_non_authoritative_results_are_rejected()
    {
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-3", CyclicNoteAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(CyclicNoteAttemptLedger.Empty, FailedResult(), receipt, BatchId, PeriodKey, TaskId, out var failed));
        Assert.Null(failed);
        var unproven = new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.Unproven, [], [], [], []);
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(CyclicNoteAttemptLedger.Empty, unproven, receipt, BatchId, PeriodKey, TaskId, out var noProof));
        Assert.Null(noProof);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_is_rejected()
    {
        var rejected = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "rejected", "receipt-4", CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(CyclicNoteAttemptLedger.Empty, ConfirmedResult(), rejected, BatchId, PeriodKey, TaskId, out var a));
        Assert.Null(a);
        var wrongTarget = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 999, "granted", "receipt-5", CyclicNoteAttemptCodec.Serialize(ChangedLedger()));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(CyclicNoteAttemptLedger.Empty, ConfirmedResult(), wrongTarget, BatchId, PeriodKey, TaskId, out var b));
        Assert.Null(b);
    }
}
