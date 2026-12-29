using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicStoryReceiptAdoptionStoreTests : IDisposable
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-story-adopt-" + Guid.NewGuid().ToString("N"));

    private static CyclicStoryAttemptLedger LedgerWith(CyclicStoryAttemptPhase phase) => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), phase)));

    private static Observation ReceiptObservation(EventUpdate receipt, ActionId? actionId = null, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [receipt], status, null);

    private CyclicStoryAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Legal_confirmation_writes_receipt_ledger_and_repeat_is_already_adopted()
    {
        var store = Store();
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        store.Write(LedgerWith(CyclicStoryAttemptPhase.InFlight));
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx));
        var read = store.Read();
        Assert.Equal(CyclicStoryAttemptFileStatus.Valid, read.Status);
        Assert.Equal(confirmed, read.Ledger);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.AlreadyAdopted,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx));
    }

    [Fact]
    public void Unlinked_observation_never_writes()
    {
        var store = Store();
        var inFlight = LedgerWith(CyclicStoryAttemptPhase.InFlight);
        store.Write(inFlight);
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-2", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, ActionId.New()), Action, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(inFlight, store.Read().Ledger);
    }

    [Fact]
    public void Invalid_stored_state_is_unavailable_and_untouched()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "attempts.json");
        File.WriteAllText(path, "{not-json");
        var store = Store();
        var confirmed = LedgerWith(CyclicStoryAttemptPhase.Confirmed);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-3", CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Unavailable,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, ReceiptObservation(receipt, Action), Action, BatchId, PeriodKey, OrderIdx));
        Assert.Equal("{not-json", File.ReadAllText(path));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
