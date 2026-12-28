using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Independent safety-boundary regression for the evaluation-only cyclic adapters: the registered
/// compositions expose no strategy, executor or external-system surface, a receipt or snapshot
/// tied to another action never confirms this action, a bare ledger change never confirms, and
/// precondition evaluation is a pure read of the projection.
/// </summary>
public sealed class CyclicEvaluationSafetyBoundaryTests
{
    private const long BatchId = 77;
    private const long OrderIdx = 3;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static StateProjection StoryProjection(CyclicStoryAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicStoryEvaluationStateMapper.ToGameState(ledger), null);

    private static StateProjection NoteProjection(CyclicNoteAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicNoteEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord StoryAction(CyclicStoryAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicStoryEvaluationContracts.EvaluateAction,
        CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicStoryEvaluationContracts.PreconditionContract,
            CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx))],
        CyclicStoryEvaluationValues.CreateExpectedEffects(CyclicStoryAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicStoryEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ActionRecord NoteAction(CyclicNoteAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicNoteEvaluationContracts.EvaluateAction,
        CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicNoteEvaluationContracts.PreconditionContract,
            CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId))],
        CyclicNoteEvaluationValues.CreateExpectedEffects(CyclicNoteAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicNoteEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord StoryObservation(ActionId? actionId, NormalizedUpdate update) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [update], ObservationProcessingStatus.Applied, null);

    private static ObservationRecord NoteObservation(ActionId? actionId, NormalizedUpdate update) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [update], ObservationProcessingStatus.Applied, null);

    private static CyclicStoryAttemptLedger StoryChanged() => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed)));

    private static CyclicNoteAttemptLedger NoteChanged() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));

    [Fact]
    public void Story_host_composition_registers_no_dispatch_surface()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicStoryEvaluationAdapters(new CyclicStoryEvaluationHostConfiguration(
            new CyclicStoryOrderPolicy(true), new CyclicStoryOrderReadModel(true, 4003, 2, BatchId, true, true, true, 0, 5,
                ImmutableArray.Create(new CyclicStoryOrderSnapshot(OrderIdx, CyclicStoryFact.Yes, CyclicStoryFact.No, 0, 10, false))), PeriodKey));
        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IStrategy>());
        Assert.Empty(provider.GetServices<IActionExecutor>());
        Assert.Empty(provider.GetServices<IExternalSystemAdapter>());
        Assert.NotNull(provider.GetService<IActionVerifier>());
        Assert.NotNull(provider.GetService<IPreconditionEvaluator>());
        var catalog = provider.GetRequiredService<IActionCatalog>();
        Assert.True(catalog.TryGet(CyclicStoryEvaluationContracts.EvaluateAction, out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.cyclicstory.ledger.claim"), out _));
        var verifier = provider.GetRequiredService<IActionVerifier>();
        Assert.Equal([CyclicStoryEvaluationContracts.LedgerJsonPath], verifier.DeclareAffectedPaths(StoryAction(CyclicStoryAttemptLedger.Empty)));
        Assert.Empty(verifier.DeclareAffectedPaths(StoryAction(CyclicStoryAttemptLedger.Empty) with { ActionType = new ActionType("some.other.action") }));
    }

    [Fact]
    public void Note_host_composition_registers_no_dispatch_surface()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicNoteEvaluationAdapters(new CyclicNoteEvaluationHostConfiguration(
            new CyclicNoteRewardPolicy(true), new CyclicNoteRewardReadModel(true, 4002, 2, BatchId, true, true, true, true, true,
                ImmutableArray.Create(new CyclicNoteTaskSlot(TaskId, CyclicNoteFact.Yes, CyclicNoteFact.Yes, CyclicNoteFact.No))), PeriodKey));
        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IStrategy>());
        Assert.Empty(provider.GetServices<IActionExecutor>());
        Assert.Empty(provider.GetServices<IExternalSystemAdapter>());
        Assert.NotNull(provider.GetService<IActionVerifier>());
        Assert.NotNull(provider.GetService<IPreconditionEvaluator>());
        var catalog = provider.GetRequiredService<IActionCatalog>();
        Assert.True(catalog.TryGet(CyclicNoteEvaluationContracts.EvaluateAction, out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.cyclicnote.ledger.claim"), out _));
    }

    [Fact]
    public void Story_receipt_linked_to_another_action_never_confirms()
    {
        var action = StoryAction(CyclicStoryAttemptLedger.Empty);
        var changed = StoryChanged();
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-boundary-1",
            CyclicStoryAttemptCodec.Serialize(changed));
        var result = new CyclicStoryVerifier().Evaluate(new VerificationContext(action, action.Baseline, StoryProjection(changed),
            [StoryObservation(ActionId.New(), receipt)], [], Now, false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict);
        Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Note_receipt_linked_to_another_action_never_confirms()
    {
        var action = NoteAction(CyclicNoteAttemptLedger.Empty);
        var changed = NoteChanged();
        var receipt = CyclicNoteRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, TaskId, "granted", "receipt-boundary-2",
            CyclicNoteAttemptCodec.Serialize(changed));
        var result = new CyclicNoteVerifier().Evaluate(new VerificationContext(action, action.Baseline, NoteProjection(changed),
            [NoteObservation(ActionId.New(), receipt)], [], Now, false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict);
        Assert.Empty(result.Proofs);
    }

    [Fact]
    public void Story_snapshot_only_ledger_change_never_confirms()
    {
        var action = StoryAction(CyclicStoryAttemptLedger.Empty);
        var changed = StoryChanged();
        var snapshot = new FullSnapshot(CyclicStoryEvaluationStateMapper.ToGameState(changed));
        var result = new CyclicStoryVerifier().Evaluate(new VerificationContext(action, action.Baseline, StoryProjection(changed),
            [StoryObservation(action.Id, snapshot)], [], Now, false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict);
        Assert.Empty(result.Proofs);
        Assert.Equal(CausalityAssessment.Unproven, result.Causality);
    }

    [Fact]
    public void Note_snapshot_only_ledger_change_never_confirms()
    {
        var action = NoteAction(CyclicNoteAttemptLedger.Empty);
        var changed = NoteChanged();
        var snapshot = new FullSnapshot(CyclicNoteEvaluationStateMapper.ToGameState(changed));
        var result = new CyclicNoteVerifier().Evaluate(new VerificationContext(action, action.Baseline, NoteProjection(changed),
            [NoteObservation(action.Id, snapshot)], [], Now, false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict);
        Assert.Empty(result.Proofs);
        Assert.Equal(CausalityAssessment.Unproven, result.Causality);
    }

    [Fact]
    public void Story_precondition_evaluation_is_pure_and_repeatable()
    {
        var evaluator = new CyclicStoryPreconditionEvaluator(new CyclicStoryOrderPolicy(true),
            new CyclicStoryOrderReadModel(true, 4003, 2, BatchId, true, true, true, 0, 5,
                ImmutableArray.Create(new CyclicStoryOrderSnapshot(OrderIdx, CyclicStoryFact.Yes, CyclicStoryFact.No, 0, 10, false))), PeriodKey);
        var projection = StoryProjection(CyclicStoryAttemptLedger.Empty);
        var args = CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, OrderIdx);
        var first = evaluator.Evaluate(args, projection);
        var second = evaluator.Evaluate(args, projection);
        Assert.Equal(PreconditionStatus.Satisfied, first.Status);
        Assert.Equal(PreconditionStatus.Satisfied, second.Status);
        Assert.True(CyclicStoryEvaluationStateMapper.TryToLedger(projection.GameState!, out var ledger));
        Assert.Equal(CyclicStoryAttemptLedger.Empty, ledger);
    }
}
