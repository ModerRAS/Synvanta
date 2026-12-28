using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteReceiptAdoptionStoreTests : IDisposable
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-note-adopt-" + Guid.NewGuid().ToString("N"));

    private static CyclicNoteAttemptLedger LedgerWith(CyclicNoteAttemptPhase phase) => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), phase)));

    private static VerificationResult BoundConfirmedResult(string receiptId, CyclicNoteAttemptLedger receiptLedger)
    {
        var observationId = ObservationId.New();
        var binding = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, TaskId, receiptId, CyclicNoteAttemptCodec.Serialize(receiptLedger));
        return new(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
            CausalityAssessment.ProvenByAuthoritativeLink, [], [], [observationId],
            [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, binding, [observationId])]);
    }

    private static VerificationResult FailedResult() => new(VerificationVerdict.Failed, EffectObservation.NotObserved,
        CausalityAssessment.ProvenByAuthoritativeLink, [], [], [ObservationId.New()],
        [new VerificationProof(VerificationProofKind.AuthoritativeRejection, "authoritative rejection", [ObservationId.New()])]);

    private CyclicNoteAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"));

    [Fact]
    public void Bound_legal_confirmation_writes_receipt_ledger_and_repeat_is_already_adopted()
    {
        var store = Store();
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        store.Write(LedgerWith(CyclicNoteAttemptPhase.InFlight));
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, BoundConfirmedResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, TaskId));
        var read = store.Read();
        Assert.Equal(CyclicNoteAttemptFileStatus.Valid, read.Status);
        Assert.Equal(confirmed, read.Ledger);
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.AlreadyAdopted,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, BoundConfirmedResult("receipt-1", confirmed), receipt, BatchId, PeriodKey, TaskId));
    }

    [Fact]
    public void Rejected_verdict_never_writes()
    {
        var store = Store();
        var inFlight = LedgerWith(CyclicNoteAttemptPhase.InFlight);
        store.Write(inFlight);
        var confirmed = LedgerWith(CyclicNoteAttemptPhase.Confirmed);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-2", CyclicNoteAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, FailedResult(), receipt, BatchId, PeriodKey, TaskId));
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
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, BoundConfirmedResult("receipt-3", confirmed), receipt, BatchId, PeriodKey, TaskId));
        Assert.Equal("{not-json", File.ReadAllText(path));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}