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

public sealed class CyclicStoryEvaluationHostCompositionTests
{
    private const long BatchId = 77;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static CyclicStoryOrderReadModel EligibleModel() => new(true, 4003, 2, BatchId, true, true, true, 0, 5,
        ImmutableArray.Create(new CyclicStoryOrderSnapshot(3, CyclicStoryFact.Yes, CyclicStoryFact.No, 0, 10, false)));

    private static CyclicStoryEvaluationHostConfiguration Configuration(bool submitEnabled = true) =>
        new(new CyclicStoryOrderPolicy(submitEnabled), EligibleModel(), PeriodKey);

    private static StateProjection Projection(CyclicStoryAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicStoryEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord ActionFor(CyclicStoryAttemptLedger baseline) => new(ActionId.New(), DecisionId.New(),
        CyclicStoryEvaluationContracts.EvaluateAction,
        CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicStoryEvaluationContracts.PreconditionContract,
            CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3))],
        CyclicStoryEvaluationValues.CreateExpectedEffects(CyclicStoryAttemptCodec.Serialize(baseline)),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicStoryEvaluationStateMapper.ToGameState(baseline)),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    private static ObservationRecord ObservationFor(ActionId? actionId, CyclicStoryAttemptLedger ledger) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, actionId, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [new FullSnapshot(CyclicStoryEvaluationStateMapper.ToGameState(ledger))],
        ObservationProcessingStatus.Applied, null);

    [Fact]
    public void Registration_resolves_only_evaluation_interfaces_without_strategy()
    {
        var services = new ServiceCollection(); var configuration = Configuration();
        Assert.Same(services, services.AddMyGardenWorldCyclicStoryEvaluationAdapters(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<CyclicStoryEvaluationHostConfiguration>());
        Assert.IsType<CyclicStoryEvaluationGameSchema>(provider.GetRequiredService<IGameStateSchema>());
        Assert.IsType<CyclicStoryObservationNormalizer>(provider.GetRequiredService<IObservationNormalizer>());
        Assert.IsType<CyclicStoryActionCatalog>(provider.GetRequiredService<IActionCatalog>());
        Assert.IsType<CyclicStoryPreconditionEvaluator>(provider.GetRequiredService<IPreconditionEvaluator>());
        Assert.IsType<CyclicStoryVerifier>(provider.GetRequiredService<IActionVerifier>());
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_configuration_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => CyclicStoryEvaluationHostComposition.AddMyGardenWorldCyclicStoryEvaluationAdapters(null!, Configuration()));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicStoryEvaluationAdapters(null!));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicStoryEvaluationAdapters(new CyclicStoryEvaluationHostConfiguration(null!, EligibleModel(), PeriodKey)));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicStoryEvaluationAdapters(new CyclicStoryEvaluationHostConfiguration(new CyclicStoryOrderPolicy(true), null!, PeriodKey)));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCyclicStoryEvaluationAdapters(new CyclicStoryEvaluationHostConfiguration(new CyclicStoryOrderPolicy(true), EligibleModel(), "  ")));
        Assert.Empty(services);
    }

    [Fact]
    public void Normalizer_projects_only_canonical_ledger_json()
    {
        var normalizer = new CyclicStoryObservationNormalizer();
        RawObservationEnvelope Envelope(string json) => new(CyclicStoryEvaluationContracts.Source, CyclicStoryEvaluationContracts.ProtocolVersion,
            null, null, null, new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        var normalized = normalizer.Normalize(Envelope("{\"version\":1,\"entries\":[]}"));
        Assert.Equal(CyclicStoryEvaluationContracts.StateSchema, normalized.Schema);
        Assert.True(CyclicStoryEvaluationStateMapper.TryToLedger(Assert.IsType<FullSnapshot>(Assert.Single(normalized.Updates)).State, out var ledger));
        Assert.Equal(CyclicStoryAttemptLedger.Empty, ledger);
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{ \"version\": 1, \"entries\": [] }")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{\"version\":2,\"entries\":[]}")));
    }

    [Fact]
    public void Precondition_satisfies_only_candidate_targets_from_current_ledger()
    {
        var evaluator = new CyclicStoryPreconditionEvaluator(new CyclicStoryOrderPolicy(true), EligibleModel(), PeriodKey);
        var satisfied = evaluator.Evaluate(CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3), Projection(CyclicStoryAttemptLedger.Empty));
        Assert.Equal(PreconditionStatus.Satisfied, satisfied.Status);
        var otherTarget = evaluator.Evaluate(CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 99), Projection(CyclicStoryAttemptLedger.Empty));
        Assert.Equal(PreconditionStatus.Unsatisfied, otherTarget.Status); Assert.Equal("CyclicStoryTargetNotCandidate", otherTarget.Code);
        var disabled = new CyclicStoryPreconditionEvaluator(new CyclicStoryOrderPolicy(false), EligibleModel(), PeriodKey);
        Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Evaluate(CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3), Projection(CyclicStoryAttemptLedger.Empty)).Status);
    }

    [Fact]
    public void Verifier_never_confirms_even_when_linked_ledger_changes()
    {
        var verifier = new CyclicStoryVerifier();
        var action = ActionFor(CyclicStoryAttemptLedger.Empty);
        var changed = new CyclicStoryAttemptLedger(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, 3), CyclicStoryAttemptPhase.Confirmed)));
        VerificationContext Context(CyclicStoryAttemptLedger current, IReadOnlyList<ObservationRecord> observations, bool deadline = false) =>
            new(action, action.Baseline, Projection(current), observations, [], Now, deadline);
        var changedResult = verifier.Evaluate(Context(changed, [ObservationFor(action.Id, changed)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, changedResult.Verdict);
        Assert.Equal(CausalityAssessment.Unproven, changedResult.Causality); Assert.Empty(changedResult.Proofs);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(changed, [])).Verdict);
        Assert.Equal(VerificationVerdict.Indeterminate, verifier.Evaluate(Context(changed, [], deadline: true)).Verdict);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, verifier.Evaluate(Context(CyclicStoryAttemptLedger.Empty, [ObservationFor(action.Id, CyclicStoryAttemptLedger.Empty)])).Verdict);
    }
}