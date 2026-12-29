using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteReceiptAdoptionStoreTests : IDisposable
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-note-adopt-" + Guid.NewGuid().ToString("N"));

    private static CyclicNoteAttemptLedger LedgerWith(CyclicNoteAttemptPhase phase) => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), phase)));

    private static Observation ReceiptObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [receipt], status, null);

    private CyclicNoteAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Legal_confirmation_writes_receipt_ledger_and_repeat_is_already_adopted()
    {
        var store = Store();
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        store.Write(LedgerWith(CyclicNoteAttemptPhase.InFlight));
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId));
        var read = store.Read();
        Assert.Equal(CyclicNoteAttemptFileStatus.Valid, read.Status);
        Assert.Equal(confirmed, read.Ledger);
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.AlreadyAdopted,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId));
    }

    [Fact]
    public void Unlinked_observation_never_writes()
    {
        var store = Store();
        var inFlight = LedgerWith(CyclicNoteAttemptPhase.InFlight);
        store.Write(inFlight);
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-2", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, ActionId.New()), Action, BatchId, PeriodKey, TaskId));
        Assert.Equal(inFlight, store.Read().Ledger);
    }

    [Fact]
    public void Invalid_stored_state_is_unavailable_and_untouched()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "attempts.json");
        File.WriteAllText(path, "{not-json");
        var store = Store();
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-3", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Unavailable,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, TaskId));
        Assert.Equal("{not-json", File.ReadAllText(path));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
