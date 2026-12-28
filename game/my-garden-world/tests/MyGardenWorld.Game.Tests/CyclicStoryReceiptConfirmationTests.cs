using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicStoryReceiptConfirmationTests
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();

    private static CyclicStoryAttemptLedger LedgerWith(CyclicStoryAttemptPhase phase) => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), phase)));

    private static Observation ReceiptObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [receipt], status, null);

    [Fact]
    public void Granted_receipt_in_linked_applied_observation_adopts_inflight_confirmation()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Granted_receipt_in_linked_applied_observation_adopts_unknown_confirmation()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-2", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.Unknown), ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Receipt_ledger_equal_to_confirmed_current_is_already_adopted()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.AlreadyAdopted,
            CyclicStoryReceiptConfirmation.Evaluate(confirmed, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(confirmed, adopted);
    }

    [Fact]
    public void Unlinked_or_quarantined_observation_is_rejected()
    {
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-4", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), ReceiptObservation(receipt, ActionId.New()), Action, BatchId, PeriodKey, OrderIdx, out var unlinked));
        Assert.Null(unlinked);
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), ReceiptObservation(receipt, Action, ObservationProcessingStatus.Quarantined), Action, BatchId, PeriodKey, OrderIdx, out var quarantined));
        Assert.Null(quarantined);
    }

    [Fact]
    public void Rejected_receipt_or_wrong_target_or_conflicting_receipts_are_rejected()
    {
        var rejected = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", "receipt-5", CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), ReceiptObservation(rejected, Action), Action, BatchId, PeriodKey, OrderIdx, out var a));
        Assert.Null(a);
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var wrongTarget = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 99, "granted", "receipt-6", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), ReceiptObservation(wrongTarget, Action), Action, BatchId, PeriodKey, OrderIdx, out var b));
        Assert.Null(b);
        var good = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-7", CyclicStoryAttemptCodec.Serialize(confirmed));
        var other = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-8", CyclicStoryAttemptCodec.Serialize(confirmed));
        var both = new Observation(ObservationId.New(), 1, CyclicStoryEvaluationContracts.Source, null, Action, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer, CyclicStoryEvaluationContracts.StateSchema,
            [good, other], ObservationProcessingStatus.Applied, null);
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(LedgerWith(CyclicStoryAttemptPhase.InFlight), both, Action, BatchId, PeriodKey, OrderIdx, out var c));
        Assert.Null(c);
    }
}
