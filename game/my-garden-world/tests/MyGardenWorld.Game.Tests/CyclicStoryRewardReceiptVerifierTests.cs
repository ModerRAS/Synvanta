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

    private static CyclicStoryAttemptLedger Ledger(params CyclicStoryAttemptEntry[] entries) => new(ImmutableArray.Create(entries));

    private static CyclicStoryAttemptEntry Target(long attemptId, CyclicStoryAttemptPhase phase) =>
        new(attemptId, new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), phase);

    private static CyclicStoryAttemptEntry Other(long attemptId, CyclicStoryAttemptPhase phase) =>
        new(attemptId, new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx + 1), phase);

    private static CyclicStoryAttemptLedger ChangedLedger() => Ledger(Target(1, CyclicStoryAttemptPhase.Confirmed));

    private static EventUpdate Granted(string receiptId, CyclicStoryAttemptLedger receiptLedger) =>
        CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", receiptId, CyclicStoryAttemptCodec.Serialize(receiptLedger));

    private static EventUpdate Rejected(string receiptId, CyclicStoryAttemptLedger receiptLedger) =>
        CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "rejected", receiptId, CyclicStoryAttemptCodec.Serialize(receiptLedger));

    // Builds a receipt event without the canonical-ledger validation of CreateEventUpdate, so a
    // malformed ledgerJson can reach the verifier and be rejected there.
    private static EventUpdate RawReceipt(string outcome, string receiptId, string ledgerJson) => new(
        CyclicStoryEvaluationContracts.ReceiptEventType, CyclicStoryEvaluationContracts.ReceiptContract,
        new DomainObject(CyclicStoryEvaluationContracts.ReceiptContract, new ObjectValue(
            [
                new DomainField("batchId", new IntegerValue(BatchId)),
                new DomainField("periodKey", new TextValue(PeriodKey)),
                new DomainField("orderIdx", new IntegerValue(OrderIdx)),
                new DomainField("outcome", new TextValue(outcome)),
                new DomainField("receiptId", new TextValue(receiptId)),
                new DomainField("ledgerJson", new TextValue(ledgerJson)),
            ])));

    private static VerificationContext Context(ActionRecord action, CyclicStoryAttemptLedger current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, false);

    private static void AssertIndeterminate(VerificationResult result)
    {
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Granted_receipt_confirms_with_authoritative_success_proof()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = ChangedLedger();
        var receipt = Granted("receipt-1", changed);
        var observation = ReceiptObservation(action.Id, receipt);
        // The current ledger holds the InFlight attempt; only its SettleInFlight transition to
        // Confirmed may be confirmed by the receipt.
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [observation]));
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
    public void Granted_receipt_from_unknown_current_confirms()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-unknown", ChangedLedger());
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.Unknown)), [ReceiptObservation(action.Id, receipt)]));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(result.Proofs).Kind);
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
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, 99, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(ChangedLedger()));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, receipt)]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Receipt_with_wrong_contract_version_does_not_confirm()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-4", ChangedLedger());
        var wrong = new EventUpdate(receipt.EventType, new DomainContractRef("mygarden.cyclicstory.ledger.receipt", 2), receipt.Payload);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, wrong)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict); Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Receipt_with_duplicate_field_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-5", ChangedLedger());
        var duplicate = new EventUpdate(receipt.EventType, receipt.Contract,
            new DomainObject(receipt.Payload.Contract, new ObjectValue([.. receipt.Payload.Values.Fields, new DomainField("batchId", new IntegerValue(BatchId))])));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, duplicate)]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Unlinked_or_quarantined_receipt_does_not_confirm()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-6", ChangedLedger());
        var current = Ledger(Target(1, CyclicStoryAttemptPhase.InFlight));
        var verifier = new CyclicStoryVerifier();
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, current, [ReceiptObservation(ActionId.New(), receipt)])).Verdict);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(action, current, [ReceiptObservation(action.Id, receipt, ObservationProcessingStatus.Quarantined)])).Verdict);
    }

    [Fact]
    public void Conflicting_receipts_are_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var granted = Granted("receipt-7", ChangedLedger());
        var rejected = Rejected("receipt-8", ChangedLedger());
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, granted), ReceiptObservation(action.Id, rejected)]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_with_stale_ledger_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-9", CyclicStoryAttemptLedger.Empty);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, receipt)]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void IsRelevant_accepts_receipt_event_without_action_link()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-10", ChangedLedger());
        Assert.True(new CyclicStoryVerifier().IsRelevant(action, ReceiptObservation(null, receipt), Projection(CyclicStoryAttemptLedger.Empty)));
    }

    [Fact]
    public void Receipt_roundtrip_reads_strictly_and_rejects_bad_outcome()
    {
        var changed = ChangedLedger();
        var receipt = Granted("receipt-11", changed);
        Assert.True(CyclicStoryRewardReceipt.TryRead(receipt, BatchId, PeriodKey, OrderIdx, out var outcome, out var receiptId, out var ledgerJson));
        Assert.Equal("granted", outcome); Assert.Equal("receipt-11", receiptId); Assert.Equal(CyclicStoryAttemptCodec.Serialize(changed), ledgerJson);
        Assert.False(CyclicStoryRewardReceipt.TryRead(receipt, BatchId, PeriodKey, 999, out _, out _, out _));
        Assert.Throws<ArgumentException>(() => CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "maybe", "receipt-12", CyclicStoryAttemptCodec.Serialize(changed)));
    }

    [Fact]
    public void Granted_receipt_with_duplicate_attempt_id_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        const string duplicateAttemptIdJson = """{"version":1,"entries":[{"attemptId":1,"batchId":77,"periodKey":"period-1","orderIdx":3,"phase":3},{"attemptId":1,"batchId":77,"periodKey":"period-1","orderIdx":4,"phase":3}]}""";
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, RawReceipt("granted", "receipt-dup", duplicateAttemptIdJson))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_for_wrong_entry_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        // The receipt confirms a different orderIdx entry and omits the evaluated target.
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, Granted("receipt-wrong-entry", Ledger(Other(1, CyclicStoryAttemptPhase.Confirmed))))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_with_wrong_attempt_id_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, Granted("receipt-wrong-id", Ledger(Target(2, CyclicStoryAttemptPhase.Confirmed))))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_deleting_an_entry_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var current = Ledger(Other(1, CyclicStoryAttemptPhase.Confirmed), Target(2, CyclicStoryAttemptPhase.InFlight));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, current, [ReceiptObservation(action.Id, Granted("receipt-delete", Ledger(Target(2, CyclicStoryAttemptPhase.Confirmed))))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_inserting_an_entry_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receiptLedger = Ledger(Target(1, CyclicStoryAttemptPhase.Confirmed), Other(2, CyclicStoryAttemptPhase.Confirmed));
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, Granted("receipt-insert", receiptLedger))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Granted_receipt_rolling_back_the_target_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, Granted("receipt-rollback", Ledger(Target(1, CyclicStoryAttemptPhase.Pending))))]));
        AssertIndeterminate(result);
    }

    [Theory]
    [InlineData(CyclicStoryAttemptPhase.Pending)]
    [InlineData(CyclicStoryAttemptPhase.BusinessRejected)]
    [InlineData(CyclicStoryAttemptPhase.Confirmed)]
    public void Granted_receipt_from_non_confirmable_current_phase_is_indeterminate(CyclicStoryAttemptPhase phase)
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, phase)), [ReceiptObservation(action.Id, Granted("receipt-phase", ChangedLedger()))]));
        AssertIndeterminate(result);
    }

    [Fact]
    public void Rejected_receipt_with_changed_ledger_is_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var current = Ledger(Target(1, CyclicStoryAttemptPhase.InFlight));
        var verifier = new CyclicStoryVerifier();
        // A rejection paired with a moved ledger (confirmed or still in-flight) is not a failure proof.
        AssertIndeterminate(verifier.Evaluate(Context(action, current, [ReceiptObservation(action.Id, Rejected("receipt-reject-moved", ChangedLedger()))])));
        AssertIndeterminate(verifier.Evaluate(Context(action, current, [ReceiptObservation(action.Id, Rejected("receipt-reject-current", current))])));
    }

    [Fact]
    public void Same_receipt_in_two_observations_confirms()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var receipt = Granted("receipt-shared", ChangedLedger());
        var first = ReceiptObservation(action.Id, receipt);
        var second = ReceiptObservation(action.Id, receipt);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [first, second]));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Contains(first.Id, result.SupportingObservationIds);
        Assert.Contains(second.Id, result.SupportingObservationIds);
        var proof = Assert.Single(result.Proofs);
        Assert.Contains(first.Id, proof.ObservationIds);
        Assert.Contains(second.Id, proof.ObservationIds);
    }

    [Fact]
    public void Granted_receipts_with_different_receipt_ids_are_indeterminate()
    {
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var result = new CyclicStoryVerifier().Evaluate(Context(action, Ledger(Target(1, CyclicStoryAttemptPhase.InFlight)), [ReceiptObservation(action.Id, Granted("receipt-a", ChangedLedger())), ReceiptObservation(action.Id, Granted("receipt-b", ChangedLedger()))]));
        AssertIndeterminate(result);
    }
}
