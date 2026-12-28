using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicStoryRewardReceiptVerifierTests
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static StateProjection Projection(CyclicStoryAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicStoryEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord ActionFor(CyclicStoryAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicStoryEvaluationContracts.EvaluateAction,
        CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicStoryEvaluationContracts.PreconditionContract,
            CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx))],
        CyclicStoryEvaluationValues.CreateExpectedEffects(CyclicStoryAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicStoryEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord ReceiptObservation(ActionId? actionId, EventUpdate update, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [update], status, null);

    private static CyclicStoryAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed)));

    private static VerificationContext Context(ActionRecord action, CyclicStoryAttemptLedger current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, false);

    [Fact]
    public void Granted_receipt_confirms_with_authoritative_success_proof()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(changed));
        var observation = ReceiptObservation(action.Id, receipt);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [observation]));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Contains(observation.Id, result.SupportingObservationIds);
        var proof = Assert.Single(result.Proofs);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, proof.Kind);
        Assert.Equal(ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", BatchId, PeriodKey, OrderIdx, "receipt-1", CyclicStoryAttemptCodec.Serialize(changed)), proof.Description);
        Assert.Contains(observation.Id, proof.ObservationIds);
    }

    [Fact]
    public void Rejected_receipt_fails_with_authoritative_rejection_proof()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", "receipt-2", CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        var observation = ReceiptObservation(action.Id, receipt);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, CyclicStoryAttemptLedger.Empty, [observation]));
        Assert.Equal(VerificationVerdict.Failed, result.Verdict);
        Assert.Equal(EffectObservation.NotObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeRejection, Assert.Single(result.Proofs).Kind);
    }

    [Fact]
    public void Receipt_with_wrong_target_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 99, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(changed));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Receipt_with_wrong_contract_version_does_not_confirm()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-4", CyclicStoryAttemptCodec.Serialize(changed));
        var wrong = new EventUpdate(receipt.EventType, new DomainContractRef("mygarden.cyclicstory.ledger.receipt", 2), receipt.Payload);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, wrong)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Receipt_with_duplicate_field_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-5", CyclicStoryAttemptCodec.Serialize(changed));
        var duplicate = new EventUpdate(receipt.EventType, receipt.Contract,
            new DomainObject(receipt.Payload.Contract, new ObjectValue([.. receipt.Payload.Values.Fields, new DomainField("batchId", new IntegerValue(BatchId))])));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, duplicate)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Unlinked_or_quarantined_receipt_does_not_confirm()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-6", CyclicStoryAttemptCodec.Serialize(changed));
        var verifier = new CyclicStoryVerifier();
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, changed, [ReceiptObservation(ActionId.New(), receipt)])).Verdict);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt, ObservationProcessingStatus.Quarantined)])).Verdict);
    }

    [Fact]
    public void Conflicting_receipts_are_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var granted = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-7", CyclicStoryAttemptCodec.Serialize(changed));
        var rejected = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", "receipt-8", CyclicStoryAttemptCodec.Serialize(changed));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, granted), ReceiptObservation(action.Id, rejected)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Granted_receipt_with_stale_ledger_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-9", CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void IsRelevant_accepts_receipt_event_without_action_link()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-10", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        Assert.True(new CyclicStoryVerifier().IsRelevant(action, ReceiptObservation(null, receipt), Projection(CyclicStoryAttemptLedger.Empty)));
    }

    [Fact]
    public void Receipt_roundtrip_reads_strictly_and_rejects_bad_outcome()
    {
        var changed = ChangedLedger();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-11", CyclicStoryAttemptCodec.Serialize(changed));
        Assert.True(CyclicStoryRewardReceipt.TryRead(receipt, BatchId, PeriodKey, OrderIdx, out var outcome, out var receiptId, out var ledgerJson));
        Assert.Equal("granted", outcome); Assert.Equal("receipt-11", receiptId); Assert.Equal(CyclicStoryAttemptCodec.Serialize(changed), ledgerJson);
        Assert.False(CyclicStoryRewardReceipt.TryRead(receipt, BatchId, PeriodKey, 999, out _, out _, out _));
        Assert.Throws<ArgumentException>(() => CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "maybe", "receipt-12", CyclicStoryAttemptCodec.Serialize(changed)));
    }
}
