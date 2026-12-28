using System.Collections.Immutable;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.ExperienceGuard;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Rules.CyclicStory;
using MyGardenWorld.Rules.Mail;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Independent negative tests for the receipt-adoption remediation: proof must bind to the exact
/// receipt (P0-1), the receipt ledger must be the unique legal transition from the current ledger
/// (P0-2), and coordinators must hold one cooperative exclusive lease across read/evaluate/write (P1).
/// </summary>
public sealed class CyclicReceiptRemediationNegativeTests : IDisposable
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const long OtherOrderIdx = 4;
    private const long TaskId = 101;
    private const long OtherTaskId = 102;
    private const string PeriodKey = "period-1";
    private static readonly DateOnly Period = new(2026, 12, 28);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-remediation-neg-" + Guid.NewGuid().ToString("N"));

    private static CyclicStoryAttemptEntry StoryEntry(long attemptId, CyclicStoryAttemptPhase phase, long orderIdx = OrderIdx)
        => new(attemptId, new CyclicStoryAttemptKey(BatchId, PeriodKey, orderIdx), phase);

    private static CyclicStoryAttemptLedger StoryLedger(params CyclicStoryAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static CyclicNoteAttemptEntry NoteEntry(long attemptId, CyclicNoteAttemptPhase phase, long taskId = TaskId)
        => new(attemptId, new CyclicNoteAttemptKey(BatchId, PeriodKey, taskId), phase);

    private static CyclicNoteAttemptLedger NoteLedger(params CyclicNoteAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static VerificationResult BoundStoryResult(string receiptId, CyclicStoryAttemptLedger ledger,
        long bindBatch = BatchId, string bindPeriod = PeriodKey, long bindOrder = OrderIdx,
        ObservationId? proofIdOverride = null, bool emptySupporting = false, bool noProof = false,
        VerificationVerdict verdict = VerificationVerdict.Confirmed,
        VerificationProofKind proofKind = VerificationProofKind.AuthoritativeSuccess)
    {
        var shared = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", bindBatch, bindPeriod, bindOrder,
            receiptId, CyclicStoryAttemptCodec.Serialize(ledger));
        var supporting = emptySupporting ? Array.Empty<ObservationId>() : new[] { shared };
        var proofs = noProof ? Array.Empty<VerificationProof>()
            : new[] { new VerificationProof(proofKind, binding, new[] { proofIdOverride ?? shared }) };
        return new(verdict, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink,
            [], [], supporting, proofs);
    }

    private static VerificationResult BoundNoteResult(string receiptId, CyclicNoteAttemptLedger ledger,
        long bindBatch = BatchId, string bindPeriod = PeriodKey, long bindTask = TaskId,
        ObservationId? proofIdOverride = null, bool emptySupporting = false, bool noProof = false,
        VerificationVerdict verdict = VerificationVerdict.Confirmed)
    {
        var shared = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", bindBatch, bindPeriod, bindTask,
            receiptId, CyclicNoteAttemptCodec.Serialize(ledger));
        var supporting = emptySupporting ? Array.Empty<ObservationId>() : new[] { shared };
        var proofs = noProof ? Array.Empty<VerificationProof>()
            : new[] { new VerificationProof(VerificationProofKind.AuthoritativeSuccess, binding, new[] { proofIdOverride ?? shared }) };
        return new(verdict, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink,
            [], [], supporting, proofs);
    }

    private static EventUpdate StoryReceipt(string receiptId, CyclicStoryAttemptLedger ledger,
        long batch = BatchId, string period = PeriodKey, long order = OrderIdx, string outcome = "granted")
        => CyclicStoryRewardReceipt.CreateEventUpdate(batch, period, order, outcome, receiptId, CyclicStoryAttemptCodec.Serialize(ledger));

    private static EventUpdate NoteReceipt(string receiptId, CyclicNoteAttemptLedger ledger,
        long batch = BatchId, string period = PeriodKey, long task = TaskId, string outcome = "granted")
        => CyclicNoteRewardReceipt.CreateEventUpdate(batch, period, task, outcome, receiptId, CyclicNoteAttemptCodec.Serialize(ledger));

    private static VerificationResult BoundStoryResultForJson(string receiptId, string ledgerJson)
    {
        var shared = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", BatchId, PeriodKey, OrderIdx, receiptId, ledgerJson);
        return new(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink,
            [], [], [shared], [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, binding, [shared])]);
    }

    private static EventUpdate ManualStoryReceipt(string receiptId, string ledgerJson)
        => new EventUpdate(
            CyclicStoryEvaluationContracts.ReceiptEventType,
            CyclicStoryEvaluationContracts.ReceiptContract,
            new DomainObject(
                CyclicStoryEvaluationContracts.ReceiptContract,
                new ObjectValue(
                    [
                        new DomainField("batchId", new IntegerValue(BatchId)),
                        new DomainField("periodKey", new TextValue(PeriodKey)),
                        new DomainField("orderIdx", new IntegerValue(OrderIdx)),
                        new DomainField("outcome", new TextValue("granted")),
                        new DomainField("receiptId", new TextValue(receiptId)),
                        new DomainField("ledgerJson", new TextValue(ledgerJson)),
                    ])));

    private static void AssertStoryReject(CyclicStoryAttemptLedger current, VerificationResult result, EventUpdate receipt)
    {
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(current, result, receipt, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Null(adopted);
    }

    private static void AssertNoteReject(CyclicNoteAttemptLedger current, VerificationResult result, EventUpdate receipt)
    {
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(current, result, receipt, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Null(adopted);
    }

    // P0-1: proof must bind to the actual receipt.
    [Fact]
    public void Story_proof_bound_to_wrong_batch_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, bindBatch: 999), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_proof_bound_to_wrong_period_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, bindPeriod: "period-2"), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_proof_bound_to_wrong_order_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, bindOrder: OtherOrderIdx), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_proof_bound_to_other_receipt_id_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-other", confirmed), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_proof_bound_to_other_ledger_digest_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        var inFlight = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        AssertStoryReject(current, BoundStoryResult("receipt-1", inFlight), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_proof_observation_outside_supporting_set_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, proofIdOverride: ObservationId.New()), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_empty_supporting_observations_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, emptySupporting: true), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_missing_proof_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, noProof: true), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_non_authoritative_proof_kind_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, proofKind: VerificationProofKind.AuthoritativeRejection), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_failed_verdict_with_bound_proof_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, verdict: VerificationVerdict.Failed), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_indeterminate_verdict_with_bound_proof_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed, verdict: VerificationVerdict.Indeterminate), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_rejected_outcome_receipt_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed), StoryReceipt("receipt-1", confirmed, outcome: "rejected"));
    }

    [Fact]
    public void Story_receipt_for_other_order_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed), StoryReceipt("receipt-1", confirmed, order: OtherOrderIdx));
    }

    // P0-2: receipt ledger must be the unique legal transition from the current ledger.
    [Fact]
    public void Story_receipt_ledger_deleting_other_entry_is_rejected_and_store_unchanged()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        var deletion = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", deletion), StoryReceipt("receipt-1", deletion));
        var path = Path.Combine(_directory, "attempts.json");
        var store = new CyclicStoryAttemptFileStore(path);
        store.Write(current);
        var before = File.ReadAllText(path);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, BoundStoryResult("receipt-1", deletion), StoryReceipt("receipt-1", deletion), BatchId, PeriodKey, OrderIdx));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void Story_receipt_ledger_regressing_terminal_entry_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        var regressed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.BusinessRejected, OtherOrderIdx));
        AssertStoryReject(current, BoundStoryResult("receipt-1", regressed), StoryReceipt("receipt-1", regressed));
    }

    [Fact]
    public void Story_receipt_ledger_inserting_extra_attempt_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var inserted = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        AssertStoryReject(current, BoundStoryResult("receipt-1", inserted), StoryReceipt("receipt-1", inserted));
    }

    [Fact]
    public void Story_receipt_ledger_inserting_second_inflight_entry_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var inserted = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.InFlight, OtherOrderIdx));
        AssertStoryReject(current, BoundStoryResult("receipt-1", inserted), StoryReceipt("receipt-1", inserted));
    }

    [Fact]
    public void Story_pending_target_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Pending));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_business_rejected_target_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.BusinessRejected));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, BoundStoryResult("receipt-1", confirmed), StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_equal_unconfirmed_ledger_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        AssertStoryReject(current, BoundStoryResult("receipt-1", current), StoryReceipt("receipt-1", current));
    }

    [Fact]
    public void Story_stale_receipt_ledger_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Unknown));
        var stale = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        AssertStoryReject(current, BoundStoryResult("receipt-1", stale), StoryReceipt("receipt-1", stale));
    }

    [Fact]
    public void Story_invalid_receipt_ledger_with_duplicate_attempt_id_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        // Hand-built canonical-shaped JSON with a duplicate attemptId: TryRead must reject it before any adoption.
        const string duplicateJson = "{\"version\":1,\"entries\":[" +
            "{\"attemptId\":1,\"batchId\":77,\"periodKey\":\"period-1\",\"orderIdx\":3,\"phase\":3}," +
            "{\"attemptId\":1,\"batchId\":77,\"periodKey\":\"period-1\",\"orderIdx\":4,\"phase\":3}]}";
        AssertStoryReject(current, BoundStoryResultForJson("receipt-1", duplicateJson), ManualStoryReceipt("receipt-1", duplicateJson));
    }

    // Note mirrors of the same defects.
    [Fact]
    public void Note_proof_bound_to_wrong_task_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        var confirmed = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, BoundNoteResult("receipt-1", confirmed, bindTask: OtherTaskId), NoteReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Note_proof_bound_to_other_ledger_digest_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        var confirmed = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        var inFlight = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        AssertNoteReject(current, BoundNoteResult("receipt-1", inFlight), NoteReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Note_receipt_ledger_deleting_other_entry_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight), NoteEntry(2, CyclicNoteAttemptPhase.Confirmed, OtherTaskId));
        var deletion = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, BoundNoteResult("receipt-1", deletion), NoteReceipt("receipt-1", deletion));
    }

    [Fact]
    public void Note_pending_target_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Pending));
        var confirmed = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, BoundNoteResult("receipt-1", confirmed), NoteReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Note_equal_unconfirmed_ledger_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        AssertNoteReject(current, BoundNoteResult("receipt-1", current), NoteReceipt("receipt-1", current));
    }

    // P1: one cooperative exclusive lease across read, evaluate and write.
    [Fact]
    public void Story_adoption_held_lease_is_unavailable_and_bytes_unchanged_then_adopted_after_release()
    {
        var path = Path.Combine(_directory, "story-adopt.json");
        var store = new CyclicStoryAttemptFileStore(path);
        var inFlight = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        store.Write(inFlight);
        var before = File.ReadAllText(path);
        var receipt = StoryReceipt("receipt-1", confirmed);
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Unavailable,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, BoundStoryResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(before, File.ReadAllText(path));
        held.Dispose();
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, BoundStoryResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(confirmed, store.Read().Ledger);
    }

    [Fact]
    public void YzCall_reserve_and_mark_attempted_held_lease_unavailable_then_succeed_after_release()
    {
        var path = Path.Combine(_directory, "yzcall.json");
        var store = new YzCallAttemptFileStore(path);
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        Assert.False(File.Exists(path));
        held.Dispose();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        using var heldAgain = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(heldAgain);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        heldAgain.Dispose();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted, YzCallAttemptCoordinator.MarkAttempted(store, 1));
    }

    [Fact]
    public void Mail_reserve_held_lease_unavailable_then_reserved_after_release()
    {
        var path = Path.Combine(_directory, "mail.json");
        var store = new MailAttemptFileStore(path);
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.Reserve(store, 1, 10, 20));
        Assert.False(File.Exists(path));
        held.Dispose();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 10, 20));
    }

    [Fact]
    public void ExperienceGuard_manual_rearm_held_lease_unavailable_then_applied_after_release()
    {
        var path = Path.Combine(_directory, "follow.json");
        var store = new ExperienceGuardFollowStateStore(path);
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var (blockedOutcome, blockedTransition) = ExperienceGuardFollowStateCoordinator.TryManualRearm(store, true, 10);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unavailable, blockedOutcome);
        Assert.Null(blockedTransition);
        Assert.False(File.Exists(path));
        held.Dispose();
        var (outcome, _) = ExperienceGuardFollowStateCoordinator.TryManualRearm(store, true, 10);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Applied, outcome);
    }

    [Fact]
    public void YzCall_receipt_evaluator_held_lease_is_indeterminate_then_confirmed_after_release()
    {
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-eval.json"));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        var receiptJson = YzCallReceiptRules.SerializeReceipt(new YzCallReceiptRules.YzCallReceipt(5801, Period, YzCallReceiptRules.GrantedOutcome, "receipt-1"));
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, YzCallReceiptEvaluator.Evaluate(store, receiptJson).Verdict);
        held.Dispose();
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Confirmed, YzCallReceiptEvaluator.Evaluate(store, receiptJson).Verdict);
    }

    [Fact]
    public void Mail_receipt_evaluator_held_lease_is_indeterminate_then_confirmed_after_release()
    {
        var store = new MailAttemptFileStore(Path.Combine(_directory, "mail-eval.json"));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 10, 20));
        var receiptJson = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(10, 20, MailReceiptRules.GrantedOutcome, "receipt-1"));
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Indeterminate, MailReceiptEvaluator.Evaluate(store, receiptJson).Verdict);
        held.Dispose();
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed, MailReceiptEvaluator.Evaluate(store, receiptJson).Verdict);
    }

    [Fact]
    public void YzCall_concurrent_reserves_distinct_keys_all_reserved_no_lost_updates()
    {
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-concurrent.json"));
        var results = new YzCallAttemptCoordinator.CoordinatorOutcome[16];
        // The lease is non-blocking: a busy attempt reports Unavailable, so callers retry it.
        Parallel.For(0, 16, i =>
        {
            var outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5800 + i, Period);
            while (outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable)
                outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5800 + i, Period);
            results[i] = outcome;
        });
        Assert.All(results, outcome => Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, outcome));
        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        Assert.Equal(16, read.Ledger!.Entries.Length);
    }

    [Fact]
    public void YzCall_concurrent_reserves_same_key_exactly_one_reserved()
    {
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-same-key.json"));
        var results = new YzCallAttemptCoordinator.CoordinatorOutcome[8];
        Parallel.For(0, 8, i =>
        {
            var outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5801, Period);
            while (outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable)
                outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5801, Period);
            results[i] = outcome;
        });
        Assert.Equal(1, results.Count(outcome => outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Reserved));
        Assert.Equal(7, results.Count(outcome => outcome == YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded));
        var read = store.Read();
        Assert.Single(read.Ledger!.Entries);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
