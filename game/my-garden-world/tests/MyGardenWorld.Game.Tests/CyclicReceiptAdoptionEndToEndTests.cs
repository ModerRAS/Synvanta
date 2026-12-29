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

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

/// <summary>End-to-end: a real verifier confirms from raw observations, and adoption succeeds
// from the same raw observation alone. Adoption never takes a VerificationResult, so a
// hand-written Confirmed result/proof cannot adopt anything.
/// </summary>
public sealed class CyclicReceiptAdoptionEndToEndTests : IDisposable
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-e2e-" + Guid.NewGuid().ToString("N"));

    private static StateProjection StoryProjection(CyclicStoryAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicStoryEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord StoryAction(CyclicStoryAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicStoryEvaluationContracts.EvaluateAction,
        CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicStoryEvaluationContracts.PreconditionContract,
            CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx))],
        CyclicStoryEvaluationValues.CreateExpectedEffects(CyclicStoryAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicStoryEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord StoryReceiptObservation(ActionId? actionId, EventUpdate update) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [update], ObservationProcessingStatus.Applied, null);

    private static StateProjection NoteProjection(CyclicNoteAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicNoteEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord NoteAction(CyclicNoteAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicNoteEvaluationContracts.EvaluateAction,
        CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicNoteEvaluationContracts.PreconditionContract,
            CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId))],
        CyclicNoteEvaluationValues.CreateExpectedEffects(CyclicNoteAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicNoteEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord NoteReceiptObservation(ActionId? actionId, EventUpdate update) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [update], ObservationProcessingStatus.Applied, null);

    [Fact]
    public void Real_story_verifier_confirmation_then_raw_observation_adopts()
    {
        var store = new CyclicStoryAttemptFileStore(Path.Combine(_directory, "story.json"), new FileSystemLedgerStorage());
        var inFlight = new CyclicStoryAttemptLedger(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.InFlight)));
        var confirmed = new CyclicStoryAttemptLedger(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed)));
        store.Write(inFlight);
        var action = StoryAction(inFlight);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(confirmed));
        var observation = StoryReceiptObservation(action.Id, receipt);
        var result = new CyclicStoryVerifier().Evaluate(new VerificationContext(action, action.Baseline, StoryProjection(inFlight), [observation], [], Now, false));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        // Adoption uses only the raw observation, not the verifier result.
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, observation, action.Id, BatchId, PeriodKey, OrderIdx));
        Assert.Equal(confirmed, store.Read().Ledger);
    }

    [Fact]
    public void Real_note_verifier_confirmation_then_raw_observation_adopts()
    {
        var store = new CyclicNoteAttemptFileStore(Path.Combine(_directory, "note.json"), new FileSystemLedgerStorage());
        var inFlight = new CyclicNoteAttemptLedger(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.InFlight)));
        var confirmed = new CyclicNoteAttemptLedger(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));
        store.Write(inFlight);
        var action = NoteAction(inFlight);
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-1", CyclicNoteAttemptCodec.Serialize(confirmed));
        var observation = NoteReceiptObservation(action.Id, receipt);
        var result = new CyclicNoteVerifier().Evaluate(new VerificationContext(action, action.Baseline, NoteProjection(inFlight), [observation], [], Now, false));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(CyclicNoteReceiptAdoptionStore.AdoptionOutcome.Adopted,
            CyclicNoteReceiptAdoptionStore.TryAdopt(store, observation, action.Id, BatchId, PeriodKey, TaskId));
        Assert.Equal(confirmed, store.Read().Ledger);
    }

    [Fact]
    public void Unlinked_receipt_observation_is_rejected_and_store_unchanged()
    {
        var store = new CyclicStoryAttemptFileStore(Path.Combine(_directory, "forged.json"), new FileSystemLedgerStorage());
        var inFlight = new CyclicStoryAttemptLedger(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.InFlight)));
        var confirmed = new CyclicStoryAttemptLedger(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed)));
        store.Write(inFlight);
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-1", CyclicStoryAttemptCodec.Serialize(confirmed));
        // A receipt detached from the action it claims to prove: no verifier call, no result.
        var observation = StoryReceiptObservation(ActionId.New(), receipt);
        Assert.Equal(CyclicStoryReceiptAdoptionStore.AdoptionOutcome.Rejected,
            CyclicStoryReceiptAdoptionStore.TryAdopt(store, observation, ActionId.New(), BatchId, PeriodKey, OrderIdx));
        Assert.Equal(inFlight, store.Read().Ledger);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
