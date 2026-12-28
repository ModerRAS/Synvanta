using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteReceiptConfirmationTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();

    private static CyclicNoteAttemptLedger LedgerWith(CyclicNoteAttemptPhase phase) => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), phase)));

    private static Observation ReceiptObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [receipt], status, null);

    [Fact]
    public void Granted_receipt_in_linked_applied_observation_adopts_inflight_confirmation()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Granted_receipt_in_linked_applied_observation_adopts_unknown_confirmation()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-2", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.Unknown), ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_confirmed_current_is_already_adopted()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-3", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicNoteReceiptConfirmation.Evaluate(confirmed, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Unlinked_or_quarantined_observation_is_rejected()
    {
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-4", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), ReceiptObservation(receipt, ActionId.New()), Action, BatchId, PeriodKey, TaskId, out var unlinked));
        Assert.Null(unlinked);
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), ReceiptObservation(receipt, Action, ObservationProcessingStatus.Quarantined), Action, BatchId, PeriodKey, TaskId, out var quarantined));
        Assert.Null(quarantined);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_or_conflicting_receipts_are_rejected()
    {
        var rejected = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "rejected", "receipt-5", CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), ReceiptObservation(rejected, Action), Action, BatchId, PeriodKey, TaskId, out var a));
        Assert.Null(a);
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var wrongTarget = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 999, "granted", "receipt-6", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), ReceiptObservation(wrongTarget, Action), Action, BatchId, PeriodKey, TaskId, out var b));
        Assert.Null(b);
        var good = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-7", CyclicNoteAttemptCodec.Serialize(confirmed));
        var other = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-8", CyclicNoteAttemptCodec.Serialize(confirmed));
        var both = new Observation(ObservationId.New(), 1, CyclicNoteEvaluationContracts.Source, null, Action, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer, CyclicNoteEvaluationContracts.StateSchema,
            [good, other], ObservationProcessingStatus.Applied, null);
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(LedgerWith(CyclicNoteAttemptPhase.InFlight), both, Action, BatchId, PeriodKey, TaskId, out var c));
        Assert.Null(c);
    }
}
