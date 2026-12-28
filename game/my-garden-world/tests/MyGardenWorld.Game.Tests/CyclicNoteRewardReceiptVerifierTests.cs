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

public sealed class CyclicNoteRewardReceiptVerifierTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static StateProjection Projection(CyclicNoteAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicNoteEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord ActionFor(CyclicNoteAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicNoteEvaluationContracts.EvaluateAction,
        CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicNoteEvaluationContracts.PreconditionContract,
            CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId))],
        CyclicNoteEvaluationValues.CreateExpectedEffects(CyclicNoteAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicNoteEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord ReceiptObservation(ActionId? actionId, EventUpdate update, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [update], status, null);

    private static CyclicNoteAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));

    private static VerificationContext Context(ActionRecord action, CyclicNoteAttemptLedger current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, false);

    [Fact]
    public void Granted_receipt_confirms_with_authoritative_success_proof()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(changed));
        var observation = ReceiptObservation(action.Id, receipt);
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [observation]));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Contains(observation.Id, result.SupportingObservationIds);
        var proof = Assert.Single(result.Proofs);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, proof.Kind);
        Assert.Equal(ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, TaskId, "receipt-1", CyclicNoteAttemptCodec.Serialize(changed)), proof.Description);
        Assert.Contains(observation.Id, proof.ObservationIds);
    }

    [Fact]
    public void Rejected_receipt_fails_with_authoritative_rejection_proof()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "rejected", "receipt-2", CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty));
        var observation = ReceiptObservation(action.Id, receipt);
        var result = new CyclicNoteVerifier().Evaluate(Context(action, CyclicNoteAttemptLedger.Empty, [observation]));
        Assert.Equal(VerificationVerdict.Failed, result.Verdict);
        Assert.Equal(EffectObservation.NotObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeRejection, Assert.Single(result.Proofs).Kind);
    }

    [Fact]
    public void Receipt_with_wrong_target_is_indeterminate()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 102, "granted", "receipt-3", CyclicNoteAttemptCodec.Serialize(changed));
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Receipt_with_wrong_contract_version_does_not_confirm()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-4", CyclicNoteAttemptCodec.Serialize(changed));
        var wrong = new EventUpdate(receipt.EventType, new DomainContractRef("mygarden.cyclicnote.ledger.receipt", 2), receipt.Payload);
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, wrong)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Receipt_with_duplicate_field_is_indeterminate()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-5", CyclicNoteAttemptCodec.Serialize(changed));
        var duplicate = new EventUpdate(receipt.EventType, receipt.Contract,
            new DomainObject(receipt.Payload.Contract, new ObjectValue([.. receipt.Payload.Values.Fields, new DomainField("batchId", new IntegerValue(BatchId))])));
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, duplicate)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Unlinked_or_quarantined_receipt_does_not_confirm()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-6", CyclicNoteAttemptCodec.Serialize(changed));
        var verifier = new CyclicNoteVerifier();
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, changed, [ReceiptObservation(ActionId.New(), receipt)])).Verdict);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt, ObservationProcessingStatus.Quarantined)])).Verdict);
    }

    [Fact]
    public void Conflicting_receipts_are_indeterminate()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var granted = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-7", CyclicNoteAttemptCodec.Serialize(changed));
        var rejected = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "rejected", "receipt-8", CyclicNoteAttemptCodec.Serialize(changed));
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, granted), ReceiptObservation(action.Id, rejected)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Granted_receipt_with_stale_ledger_is_indeterminate()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-9", CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty));
        var result = new CyclicNoteVerifier().Evaluate(Context(action, changed, [ReceiptObservation(action.Id, receipt)]));
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void IsRelevant_accepts_receipt_event_without_action_link()
    {
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-10", CyclicNoteAttemptCodec.Serialize(ChangedLedger()));
        Assert.True(new CyclicNoteVerifier().IsRelevant(action, ReceiptObservation(null, receipt), Projection(CyclicNoteAttemptLedger.Empty)));
    }

    [Fact]
    public void Receipt_roundtrip_reads_strictly_and_rejects_bad_outcome()
    {
        var changed = ChangedLedger();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-11", CyclicNoteAttemptCodec.Serialize(changed));
        Assert.True(CyclicNoteRewardReceipt.TryRead(receipt, BatchId, PeriodKey, TaskId, out var outcome, out var receiptId, out var ledgerJson));
        Assert.Equal("granted", outcome); Assert.Equal("receipt-11", receiptId); Assert.Equal(CyclicNoteAttemptCodec.Serialize(changed), ledgerJson);
        Assert.False(CyclicNoteRewardReceipt.TryRead(receipt, BatchId, PeriodKey, 999, out _, out _, out _));
        Assert.Throws<ArgumentException>(() => CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "maybe", "receipt-12", CyclicNoteAttemptCodec.Serialize(changed)));
    }
}
