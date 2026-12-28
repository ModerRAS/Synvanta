using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteEvaluationHostCompositionTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static CyclicNoteRewardReadModel EligibleModel() => new(true, 4002, 2, BatchId, true, true, true, true, true,
        ImmutableArray.Create(
            new CyclicNoteTaskSlot(TaskId, CyclicNoteFact.Yes, CyclicNoteFact.Yes, CyclicNoteFact.No),
            new CyclicNoteTaskSlot(102, CyclicNoteFact.No, CyclicNoteFact.No, CyclicNoteFact.No),
            new CyclicNoteTaskSlot(103, CyclicNoteFact.Yes, CyclicNoteFact.No, CyclicNoteFact.No)));

    private static CyclicNoteEvaluationHostConfiguration Configuration(bool rewardClaimEnabled = true) =>
        new(new CyclicNoteRewardPolicy(rewardClaimEnabled), EligibleModel(), PeriodKey);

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

    private static ObservationRecord ObservationFor(ActionId? actionId, CyclicNoteAttemptLedger ledger) => new(ObservationId.New(), 1,
        CyclicNoteEvaluationContracts.Source, null, actionId, Now, CyclicNoteEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, []), CyclicNoteEvaluationContracts.Normalizer,
        CyclicNoteEvaluationContracts.StateSchema, [new FullSnapshot(CyclicNoteEvaluationStateMapper.ToGameState(ledger))],
        ObservationProcessingStatus.Applied, null);

    [Fact]
    public void Registration_resolves_only_evaluation_interfaces_without_strategy()
    {
        var services = new ServiceCollection(); var configuration = Configuration();
        Assert.Same(services, services.AddMyGardenWorldCyclicNoteEvaluationAdapters(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<CyclicNoteEvaluationHostConfiguration>());
        Assert.IsType<CyclicNoteEvaluationGameSchema>(provider.GetRequiredService<IGameStateSchema>());
        Assert.IsType<CyclicNoteObservationNormalizer>(provider.GetRequiredService<IObservationNormalizer>());
        Assert.IsType<CyclicNoteActionCatalog>(provider.GetRequiredService<IActionCatalog>());
        Assert.IsType<CyclicNotePreconditionEvaluator>(provider.GetRequiredService<IPreconditionEvaluator>());
        Assert.IsType<CyclicNoteVerifier>(provider.GetRequiredService<IActionVerifier>());
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_configuration_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => CyclicNoteEvaluationHostComposition.AddMyGardenWorldCyclicNoteEvaluationAdapters(null!, Configuration()));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicNoteEvaluationAdapters(null!));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicNoteEvaluationAdapters(new CyclicNoteEvaluationHostConfiguration(null!, EligibleModel(), PeriodKey)));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicNoteEvaluationAdapters(new CyclicNoteEvaluationHostConfiguration(new CyclicNoteRewardPolicy(true), null!, PeriodKey)));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCyclicNoteEvaluationAdapters(new CyclicNoteEvaluationHostConfiguration(new CyclicNoteRewardPolicy(true), EligibleModel(), "  ")));
        Assert.Empty(services);
    }

    [Fact]
    public void Normalizer_projects_only_canonical_ledger_json()
    {
        var normalizer = new CyclicNoteObservationNormalizer();
        RawObservationEnvelope Envelope(string json) => new(CyclicNoteEvaluationContracts.Source, CyclicNoteEvaluationContracts.ProtocolVersion,
            null, null, null, new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        var normalized = normalizer.Normalize(Envelope("{\"version\":1,\"entries\":[]}"));
        Assert.Equal(CyclicNoteEvaluationContracts.StateSchema, normalized.Schema);
        Assert.True(CyclicNoteEvaluationStateMapper.TryToLedger(Assert.IsType<FullSnapshot>(Assert.Single(normalized.Updates)).State, out var ledger));
        Assert.Equal(CyclicNoteAttemptLedger.Empty, ledger);
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{ \"version\": 1, \"entries\": [] }")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{\"version\":2,\"entries\":[]}")));
    }

    [Fact]
    public void Precondition_satisfies_only_candidate_targets_from_current_ledger()
    {
        var evaluator = new CyclicNotePreconditionEvaluator(new CyclicNoteRewardPolicy(true), EligibleModel(), PeriodKey);
        var satisfied = evaluator.Evaluate(CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), Projection(CyclicNoteAttemptLedger.Empty));
        Assert.Equal(PreconditionStatus.Satisfied, satisfied.Status);
        var otherTarget = evaluator.Evaluate(CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, 102), Projection(CyclicNoteAttemptLedger.Empty));
        Assert.Equal(PreconditionStatus.Unsatisfied, otherTarget.Status); Assert.Equal("CyclicNoteTargetNotCandidate", otherTarget.Code);
        var disabled = new CyclicNotePreconditionEvaluator(new CyclicNoteRewardPolicy(false), EligibleModel(), PeriodKey);
        Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Evaluate(CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), Projection(CyclicNoteAttemptLedger.Empty)).Status);
    }

    [Fact]
    public void Verifier_never_confirms_even_when_linked_ledger_changes()
    {
        var verifier = new CyclicNoteVerifier();
        var action = ActionFor(CyclicNoteAttemptLedger.Empty);
        var changed = new CyclicNoteAttemptLedger(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));
        VerificationContext Context(CyclicNoteAttemptLedger current, IReadOnlyList<ObservationRecord> observations, bool deadline = false) =>
            new(action, action.Baseline, Projection(current), observations, [], Now, deadline);
        var changedResult = verifier.Evaluate(Context(changed, [ObservationFor(action.Id, changed)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, changedResult.Verdict);
        Assert.Equal(CausalityAssessment.Unproven, changedResult.Causality); Assert.Empty(changedResult.Proofs);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(changed, [])).Verdict);
        Assert.Equal(VerificationVerdict.Indeterminate, verifier.Evaluate(Context(changed, [], deadline: true)).Verdict);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(CyclicNoteAttemptLedger.Empty, [ObservationFor(action.Id, CyclicNoteAttemptLedger.Empty)])).Verdict);
    }
}
