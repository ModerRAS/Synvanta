using System.Text.Json.Nodes;
using MyGardenWorld.Game.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardVerifierTests
{
    private const string BeforeJson = """{"cultivateTot":{"cultivateMap":{"23001":{"lvl":1}}}}""";
    private const string AfterJson = """{"cultivateTot":{"cultivateMap":{"23001":{"lvl":2},"23002":{"lvl":1}}}}""";
    private static readonly UtcInstant Now = new(DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private static GameState State(string json)
    {
        Assert.True(FlowerUpgradeGuardStateMapper.TryFromSync(JsonNode.Parse(json), out var projection));
        return FlowerUpgradeGuardStateMapper.ToGameState(projection!);
    }
    private static ActionRecord Action(long flowerId = 23001, long before = 1, long gold = 80, long item = 22001, long elite = 1)
    {
        var args = FlowerUpgradeGuardGameValues.CreateArguments(flowerId);
        return new(ActionId.New(), DecisionId.New(), FlowerUpgradeGuardGameContracts.UpgradeAction, args, ObservationId.New(), new ProjectionRevision(1),
            [new Precondition(FlowerUpgradeGuardGameContracts.PreconditionContract, args)],
            FlowerUpgradeGuardGameValues.CreateExpectedEffects(flowerId, before, gold, item, elite),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, State(BeforeJson)), ActionStatus.AwaitingObservation,
            null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }
    private static StateProjection Projection(GameState state, ConsistencyStatus consistency = ConsistencyStatus.Consistent) => new(
        new ProjectionRevision(2), new RemotePosition("mygarden.sync", "fg2"), null, ObservationId.New(), consistency, state, null);
    private static ObservationRecord ObservationFor(ActionId? actionId, GameState state, ObservationProcessingStatus status = ObservationProcessingStatus.Applied) => new(
        ObservationId.New(), 1, FlowerUpgradeGuardGameContracts.Source, null, actionId, Now, FlowerUpgradeGuardGameContracts.ProtocolVersion,
        new RemotePosition("mygarden.sync", "fg3"), new RawPayload(FlowerUpgradeGuardGameContracts.PayloadContentType, []),
        FlowerUpgradeGuardGameContracts.Normalizer, FlowerUpgradeGuardGameContracts.StateSchema, [new FullSnapshot(state)], status, null);
    private static VerificationContext Context(ActionRecord action, GameState current, params ObservationRecord[] observations) => new(
        action, action.Baseline, Projection(current), observations, [], Now, false);
    private static readonly FlowerUpgradeGuardActionCatalog Catalog = new();
    private static readonly FlowerUpgradeGuardVerifier Verifier = new();

    [Fact]
    public void Catalog_accepts_only_exact_internal_action_arguments_and_expected_level_cost_evidence()
    {
        var action = FlowerUpgradeGuardGameContracts.UpgradeAction;
        var args = FlowerUpgradeGuardGameValues.CreateArguments(23001);
        var effects = FlowerUpgradeGuardGameValues.CreateExpectedEffects(23001, 1, 80, 22001, 1);
        Assert.True(Catalog.TryGet(action, out var definition)); Assert.Equal(TimeSpan.FromSeconds(60), definition.VerificationTimeout);
        Assert.True(Catalog.TryValidateParameters(action, args, out var p)); Assert.Null(p);
        Assert.True(Catalog.TryValidateExpectedEffects(action, effects, out var e)); Assert.Null(e);
        Assert.True(FlowerUpgradeGuardGameValues.TryReadArguments(args, out var flowerId)); Assert.Equal(23001, flowerId);
        Assert.True(FlowerUpgradeGuardGameValues.TryReadExpectedEffects(effects, out flowerId, out var before, out var gold, out var item, out var elite));
        Assert.Equal((23001, 1, 80, 22001, 1), (flowerId, before, gold, item, elite));
        Assert.False(Catalog.TryGet(new ActionType("other"), out _));
        Assert.False(Catalog.TryValidateParameters(new ActionType("other"), args, out _));
        Assert.False(Catalog.TryValidateExpectedEffects(new ActionType("other"), effects, out _));
        Assert.False(Catalog.TryValidateParameters(action, args with { Contract = new DomainContractRef("other", 1) }, out _));
        foreach (var bad in new DomainValue[] { new IntegerValue(0), new IntegerValue(-1), new TextValue("23001"), new NullValue() })
            Assert.False(Catalog.TryValidateParameters(action, new DomainObject(FlowerUpgradeGuardGameContracts.ArgumentContract,
                new ObjectValue([new DomainField("flowerId", bad)])), out _));
        Assert.False(Catalog.TryValidateParameters(action, new DomainObject(FlowerUpgradeGuardGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("flowerId", new IntegerValue(1)), new DomainField("flowerId", new IntegerValue(1))])), out _));
        var duplicate = new ExpectedEffects(FlowerUpgradeGuardGameContracts.EffectContract, [new ExpectedEffect(FlowerUpgradeGuardGameContracts.EffectKind,
            new DomainObject(FlowerUpgradeGuardGameContracts.EffectContract, new ObjectValue([
                new DomainField("flowerId", new IntegerValue(1)), new DomainField("beforeLevel", new IntegerValue(1)),
                new DomainField("goldCost", new IntegerValue(1)), new DomainField("eliteItemId", new IntegerValue(1)), new DomainField("goldCost", new IntegerValue(1))])))]);
        Assert.False(Catalog.TryValidateExpectedEffects(action, duplicate, out _));
        Assert.False(Catalog.TryValidateExpectedEffects(action, effects with { Contract = new DomainContractRef("other", 1) }, out _));
        Assert.False(Catalog.TryValidateExpectedEffects(action, effects with { Effects = [effects.Effects[0] with { Kind = "other" }] }, out _));
    }

    [Fact]
    public void Verifier_confirms_only_a_linked_full_snapshot_level_rise_for_the_requested_flower_and_not_unlinked_changes()
    {
        var action = Action(); var after = State(AfterJson);
        var linked = ObservationFor(action.Id, after);
        var confirmed = Verifier.Evaluate(Context(action, after, linked));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict); Assert.Equal(EffectObservation.ExpectedStateObserved, confirmed.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality); Assert.Equal([linked.Id], confirmed.SupportingObservationIds);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);
        var unlinked = ObservationFor(ActionId.New(), after);
        var pending = Verifier.Evaluate(Context(action, after, unlinked));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, pending.Verdict); Assert.Equal(EffectObservation.ExpectedStateObserved, pending.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, pending.Causality); Assert.Empty(pending.SupportingObservationIds);
        var sameLevel = ObservationFor(action.Id, State(BeforeJson));
        var noChange = Verifier.Evaluate(Context(action, State(BeforeJson), sameLevel));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, noChange.Verdict); Assert.Equal(EffectObservation.NotObserved, noChange.ObservedEffects);
        var deadline = new VerificationContext(action, action.Baseline, Projection(after), [unlinked], [], Now, true);
        var expired = Verifier.Evaluate(deadline); Assert.Equal(VerificationVerdict.Indeterminate, expired.Verdict); Assert.Empty(expired.SupportingObservationIds);
        var unprocessed = ObservationFor(action.Id, after, ObservationProcessingStatus.Quarantined);
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, Verifier.Evaluate(Context(action, after, unprocessed)).Verdict);
    }

    [Fact]
    public void Verifier_rejects_bad_binding_or_baseline_and_declares_only_the_projection_relevance()
    {
        var action = Action(); var after = State(AfterJson);
        Assert.Equal(["$.sync"], Verifier.DeclareAffectedPaths(action).Select(static p => p.ToString()));
        Assert.Empty(Verifier.DeclareAffectedPaths(action with { ActionType = new ActionType("other") }));
        var linked = ObservationFor(action.Id, after);
        var projection = Projection(after);
        Assert.True(Verifier.IsRelevant(action, linked, projection));
        Assert.True(Verifier.IsRelevant(action, ObservationFor(null, after), projection));
        Assert.True(Verifier.IsRelevant(action, ObservationFor(null, after) with { NormalizedUpdates = [new AbsoluteSet(FlowerUpgradeGuardGameContracts.SyncPath, new TextValue("{}"))] }, projection));
        Assert.False(Verifier.IsRelevant(action, ObservationFor(null, after) with { NormalizedUpdates = [new AbsoluteSet(StatePath.ForField("other"), new TextValue("{}"))] }, projection));
        var contradiction = Verifier.Evaluate(Context(Action(before: 2), after));
        Assert.Equal("FlowerUpgradeBaselineContradiction", Assert.Single(contradiction.Reasons).Code); Assert.Equal(VerificationVerdict.Indeterminate, contradiction.Verdict);
        var wrongFlower = Verifier.Evaluate(Context(action with { Parameters = FlowerUpgradeGuardGameValues.CreateArguments(23002) }, after));
        Assert.Equal("FlowerUpgradeActionInvalid", Assert.Single(wrongFlower.Reasons).Code);
        var wrongType = Verifier.Evaluate(Context(action with { ActionType = new ActionType("other") }, after));
        Assert.Equal("FlowerUpgradeActionInvalid", Assert.Single(wrongType.Reasons).Code);
        var malformedBaseline = action with { Baseline = action.Baseline with { GameState = State("{}") } };
        var unavailable = Verifier.Evaluate(new VerificationContext(malformedBaseline, malformedBaseline.Baseline, Projection(after), [linked], [], Now, false));
        Assert.Equal("FlowerUpgradeBaselineUnavailable", Assert.Single(unavailable.Reasons).Code);
    }
}
