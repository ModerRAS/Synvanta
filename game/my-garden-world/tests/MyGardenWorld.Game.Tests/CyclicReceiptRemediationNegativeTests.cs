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

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Independent negative tests for the receipt-adoption remediation: adoption re-verifies the
/// raw action-linked observation itself (P0-1), the receipt ledger must be the unique legal
/// transition from the current ledger (P0-2), and coordinators must hold one cooperative
/// exclusive lease across read/evaluate/write (P1). A caller-supplied verification result
/// or proof description is never accepted as evidence.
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
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-remediation-neg-" + Guid.NewGuid().ToString("N"));

    private static CyclicStoryAttemptEntry StoryEntry(long attemptId, CyclicStoryAttemptPhase phase, long orderIdx = OrderIdx)
        => new(attemptId, new CyclicStoryAttemptKey(BatchId, PeriodKey, orderIdx), phase);

    private static CyclicStoryAttemptLedger StoryLedger(params CyclicStoryAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static CyclicNoteAttemptEntry NoteEntry(long attemptId, CyclicNoteAttemptPhase phase, long taskId = TaskId)
        => new(attemptId, new CyclicNoteAttemptKey(BatchId, PeriodKey, taskId), phase);

    private static CyclicNoteAttemptLedger NoteLedger(params CyclicNoteAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static Observation StoryObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied)
        => new(ObservationId.New(), 1, CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
            CyclicStoryEvaluationContracts.StateSchema, [receipt], status, null);

    private static Observation NoteObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied)
        => new(ObservationId.New(), 1, CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
            CyclicNoteEvaluationContracts.StateSchema, [receipt], status, null);

    private static EventUpdate StoryReceipt(string receiptId, CyclicStoryAttemptLedger ledger,
        long batch = BatchId, string period = PeriodKey, long order = OrderIdx, string outcome = "granted")
        => CyclicStoryRewardReceipt.CreateEventUpdate(batch, period, order, outcome, receiptId, CyclicStoryAttemptCodec.Serialize(ledger));

    private static EventUpdate NoteReceipt(string receiptId, CyclicNoteAttemptLedger ledger,
        long batch = BatchId, string period = PeriodKey, long task = TaskId, string outcome = "granted")
        => CyclicNoteRewardReceipt.CreateEventUpdate(batch, period, task, outcome, receiptId, CyclicNoteAttemptCodec.Serialize(ledger));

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

    private static void AssertStoryReject(CyclicStoryAttemptLedger current, EventUpdate receipt,
        ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied)
    {
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(current, StoryObservation(receipt, actionId ?? Action, status), Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Null(adopted);
    }

    private static void AssertNoteReject(CyclicNoteAttemptLedger current, EventUpdate receipt,
        ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied)
    {
        Assert.Equal(CyclicNoteReceiptConfirmation.AdoptionDecision.Reject,
            CyclicNoteReceiptConfirmation.Evaluate(current, NoteObservation(receipt, actionId ?? Action, status), Action, BatchId, PeriodKey, TaskId, out var adopted));
        Assert.Null(adopted);
    }

    // P0-1: adoption re-verifies the raw observation; receipt identity, target, link and
    // status all come from the observation itself, never from a caller-supplied result.
    [Fact]
    public void Story_receipt_for_wrong_batch_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed, batch: 999));
    }

    [Fact]
    public void Story_receipt_for_wrong_period_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed, period: "period-2"));
    }

    [Fact]
    public void Story_receipt_for_other_order_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed, order: OtherOrderIdx));
    }

    [Fact]
    public void Story_receipt_in_unlinked_observation_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed), actionId: ActionId.New());
    }

    [Fact]
    public void Story_receipt_in_quarantined_observation_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed), status: ObservationProcessingStatus.Quarantined);
    }

    [Fact]
    public void Story_rejected_outcome_receipt_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed, outcome: "rejected"));
    }

    [Fact]
    public void Story_observation_with_two_distinct_receipts_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        var observation = new Observation(ObservationId.New(), 1, CyclicStoryEvaluationContracts.Source, null, Action, Now,
            CyclicStoryEvaluationContracts.ProtocolVersion, null, new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []),
            CyclicStoryEvaluationContracts.Normalizer, CyclicStoryEvaluationContracts.StateSchema,
            [StoryReceipt("receipt-1", confirmed), StoryReceipt("receipt-2", confirmed)], ObservationProcessingStatus.Applied, null);
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Reject,
            CyclicStoryReceiptConfirmation.Evaluate(current, observation, Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Null(adopted);
    }

    // P0-2: receipt ledger must be the unique legal transition from the current ledger.
    [Fact]
    public void Story_receipt_ledger_deleting_other_entry_is_rejected_and_store_unchanged()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        var deletion = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", deletion));
        var path = Path.Combine(_directory, "attempts.json");
        var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage());
        store.Write(current);
        var before = File.ReadAllText(path);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, StoryObservation(StoryReceipt("receipt-1", deletion), Action), Action, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void Story_receipt_ledger_regressing_terminal_entry_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        var regressed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.BusinessRejected, OtherOrderIdx));
        AssertStoryReject(current, StoryReceipt("receipt-1", regressed));
    }

    [Fact]
    public void Story_receipt_ledger_inserting_extra_attempt_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var inserted = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.Confirmed, OtherOrderIdx));
        AssertStoryReject(current, StoryReceipt("receipt-1", inserted));
    }

    [Fact]
    public void Story_receipt_ledger_inserting_second_inflight_entry_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var inserted = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed), StoryEntry(2, CyclicStoryAttemptPhase.InFlight, OtherOrderIdx));
        AssertStoryReject(current, StoryReceipt("receipt-1", inserted));
    }

    [Fact]
    public void Story_pending_target_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Pending));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_business_rejected_target_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.BusinessRejected));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        AssertStoryReject(current, StoryReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Story_equal_unconfirmed_ledger_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        AssertStoryReject(current, StoryReceipt("receipt-1", current));
    }

    [Fact]
    public void Story_stale_receipt_ledger_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Unknown));
        var stale = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        AssertStoryReject(current, StoryReceipt("receipt-1", stale));
    }

    [Fact]
    public void Story_invalid_receipt_ledger_with_duplicate_attempt_id_is_rejected()
    {
        var current = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        // Hand-built canonical-shaped JSON with a duplicate attemptId: TryRead must reject it before any adoption.
        const string duplicateJson = "{\"version\":1,\"entries\":[" +
            "{\"attemptId\":1,\"batchId\":77,\"periodKey\":\"period-1\",\"orderIdx\":3,\"phase\":3}," +
            "{\"attemptId\":1,\"batchId\":77,\"periodKey\":\"period-1\",\"orderIdx\":4,\"phase\":3}]}";
        AssertStoryReject(current, ManualStoryReceipt("receipt-1", duplicateJson));
    }

    // Note mirrors of the same defects.
    [Fact]
    public void Note_receipt_for_other_task_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        var confirmed = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, NoteReceipt("receipt-1", confirmed, task: OtherTaskId));
    }

    [Fact]
    public void Note_receipt_ledger_deleting_other_entry_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight), NoteEntry(2, CyclicNoteAttemptPhase.Confirmed, OtherTaskId));
        var deletion = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, NoteReceipt("receipt-1", deletion));
    }

    [Fact]
    public void Note_pending_target_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Pending));
        var confirmed = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.Confirmed));
        AssertNoteReject(current, NoteReceipt("receipt-1", confirmed));
    }

    [Fact]
    public void Note_equal_unconfirmed_ledger_is_rejected()
    {
        var current = NoteLedger(NoteEntry(1, CyclicNoteAttemptPhase.InFlight));
        AssertNoteReject(current, NoteReceipt("receipt-1", current));
    }

    // P1: one cooperative exclusive lease across read, evaluate and write.
    [Fact]
    public void Story_adoption_held_lease_is_unavailable_and_bytes_unchanged_then_adopted_after_release()
    {
        var path = Path.Combine(_directory, "story-adopt.json");
        var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage());
        var inFlight = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.InFlight));
        var confirmed = StoryLedger(StoryEntry(1, CyclicStoryAttemptPhase.Confirmed));
        store.Write(inFlight);
        var before = File.ReadAllText(path);
        var observation = StoryObservation(StoryReceipt("receipt-1", confirmed), Action);
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Unavailable,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, observation, Action, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(before, File.ReadAllText(path));
        held.Dispose();
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, observation, Action, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(confirmed, store.Read().Ledger);
    }

    [Fact]
    public void YzCall_reserve_and_mark_attempted_held_lease_unavailable_then_succeed_after_release()
    {
        var path = Path.Combine(_directory, "yzcall.json");
        var store = new YzCallAttemptFileStore(path, new FileSystemLedgerStorage());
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
        var store = new MailAttemptFileStore(path, new FileSystemLedgerStorage());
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
        var store = new ExperienceGuardFollowStateStore(path, new FileSystemLedgerStorage());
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
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-eval.json"), new FileSystemLedgerStorage());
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
        var store = new MailAttemptFileStore(Path.Combine(_directory, "mail-eval.json"), new FileSystemLedgerStorage());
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
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-concurrent.json"), new FileSystemLedgerStorage());
        var results = new YzCallAttemptCoordinator.CoordinatorOutcome[16];
        // The lease is non-blocking: a busy attempt reports Unavailable, so callers retry it.
        // AttemptIds must reserve in increasing order, so gate each iteration on the previous id.
        var nextAllowed = 1;
        Parallel.For(0, 16, i =>
        {
            while (Volatile.Read(ref nextAllowed) != i + 1) Thread.Sleep(1);
            var outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5800 + i, Period);
            while (outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable)
                outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5800 + i, Period);
            results[i] = outcome;
            Interlocked.Increment(ref nextAllowed);
        });
        Assert.All(results, outcome => Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, outcome));
        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        Assert.Equal(16, read.Ledger!.Entries.Length);
    }

    [Fact]
    public void YzCall_concurrent_reserves_same_key_exactly_one_reserved()
    {
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, "yzcall-same-key.json"), new FileSystemLedgerStorage());
        var results = new YzCallAttemptCoordinator.CoordinatorOutcome[8];
        Parallel.For(0, 8, i =>
        {
            var outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5801, Period);
            while (outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable)
                outcome = YzCallAttemptCoordinator.Reserve(store, i + 1, 5801, Period);
            results[i] = outcome;
        });
        Assert.Equal(1, results.Count(outcome => outcome == YzCallAttemptCoordinator.CoordinatorOutcome.Reserved));
        // Losers are rejected either because the key is already recorded or because their
        // attemptId is no longer increasing once a larger id has won the race.
        Assert.Equal(7, results.Count(outcome => outcome is YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded
            or YzCallAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing));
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
