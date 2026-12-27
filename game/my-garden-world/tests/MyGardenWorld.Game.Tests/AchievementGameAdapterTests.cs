using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Game.Achievements;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class AchievementGameAdapterTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
    private const string ValidSync = """{"taskTot":{"ach":{"progress":{"1":15,"2":5},"recvMap":{"1":0,"2":0}}}}""";

    [Fact]
    public void Normalizer_round_trips_complete_maps_and_rejects_missing_or_malformed_maps()
    {
        var normalizer = new AchievementObservationNormalizer();
        var result = normalizer.Normalize(Envelope(ValidSync));
        Assert.Equal(AchievementGameContracts.StateSchema, result.Schema);
        Assert.Equal(AchievementGameContracts.Normalizer, result.Normalizer);
        var update = Assert.IsType<FullSnapshot>(Assert.Single(result.Updates));
        Assert.True(AchievementGameStateMapper.TryToSnapshot(update.State, out var snapshot));
        Assert.Equal(15, snapshot.Progress[1]);
        Assert.Equal(0, snapshot.RecvMap[1]);
        Assert.True(AchievementGameStateMapper.TryFromSync(AchievementGameStateMapper.ToSyncValue(snapshot), out var roundTrip));
        Assert.Equal(snapshot.RecvMap, roundTrip.RecvMap);

        foreach (var invalid in new[]
        {
            """{"taskTot":{"ach":{"progress":{"1":15,"2":5}}}}""",
            """{"taskTot":{"ach":{"progress":{"1":15,"2":5},"recvMap":{"1":"0","2":0}}}}""",
            """{"taskTot":{"ach":{"progress":{"1":15,"2":-1},"recvMap":{"1":0,"2":0}}}}""",
            """{"taskTot":{"ach":{"progress":{"1":15,"2":1.5},"recvMap":{"1":0,"2":0}}}}""",
            """{"taskTot":{"ach":{"progress":{"01":15,"2":5},"recvMap":{"1":0,"2":0}}}}""",
            """{"taskTot":{"ach":[]}}""",
            """{"taskTot":{}}""",
        })
        {
            Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(invalid)));
        }
    }

    [Fact]
    public void Catalog_accepts_only_the_single_task_id_and_exact_single_effect_shape()
    {
        var catalog = new AchievementActionCatalog();
        Assert.True(catalog.TryGet(AchievementGameContracts.ClaimAction, out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.achievements.other"), out _));
        Assert.True(catalog.TryValidateParameters(AchievementGameContracts.ClaimAction, AchievementGameValues.CreateArguments(10001), out _));
        var extra = new DomainObject(AchievementGameContracts.ArgumentContract, (ObjectValue)AchievementGameValues.CreateArguments(10001).Values);
        var extraFields = extra.Values.Fields.Append(new DomainField("extra", new IntegerValue(1))).ToArray();
        Assert.False(catalog.TryValidateParameters(AchievementGameContracts.ClaimAction, new DomainObject(AchievementGameContracts.ArgumentContract, new ObjectValue(extraFields)), out _));
        Assert.True(catalog.TryValidateExpectedEffects(AchievementGameContracts.ClaimAction, AchievementGameValues.CreateExpectedEffects(10001), out _));
        var wrongKind = new ExpectedEffects(AchievementGameContracts.EffectContract,
            [new ExpectedEffect("mygarden.achievements.other", AchievementGameValues.CreateExpectedEffects(10001).Effects[0].Arguments)]);
        Assert.False(catalog.TryValidateExpectedEffects(AchievementGameContracts.ClaimAction, wrongKind, out _));
    }

    [Fact]
    public void Verifier_confirms_only_same_group_increment_one_in_a_correlated_snapshot()
    {
        var baseline = Snapshot(recv1: 0, recv2: 0);
        var current = Snapshot(recv1: 1, recv2: 0);
        var action = ActionRecordFor(baseline, 10001);
        var verifier = new AchievementVerifier();
        var linked = ObservationFor(action.Id, current);

        var confirmed = verifier.Evaluate(Context(action, current, [linked]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);

        var unrelated = verifier.Evaluate(Context(action, current, [ObservationFor(actionId: null, current)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unrelated.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, unrelated.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, unrelated.Causality);

        var wrongGroup = Snapshot(recv1: 0, recv2: 1);
        var wrongCurrent = verifier.Evaluate(Context(action, wrongGroup, [ObservationFor(action.Id, wrongGroup)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, wrongCurrent.Verdict);
        var overIncrement = Snapshot(recv1: 2, recv2: 0);
        var wrongAfter = verifier.Evaluate(Context(action, overIncrement, [ObservationFor(action.Id, overIncrement)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, wrongAfter.Verdict);
    }

    private static AchievementSnapshot Snapshot(long recv1, long recv2) =>
        new(new Dictionary<long, long> { [1] = 15, [2] = 5 }, new Dictionary<long, long> { [1] = recv1, [2] = recv2 });

    private static RawObservationEnvelope Envelope(string json) =>
        new(AchievementGameContracts.Source, AchievementGameContracts.ProtocolVersion, null, null,
            new RemotePosition("mygarden.sync", "p1"),
            new RawPayload(AchievementGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));

    private static ActionRecord ActionRecordFor(AchievementSnapshot baseline, long taskId)
    {
        var arguments = AchievementGameValues.CreateArguments(taskId);
        return new ActionRecord(
            ActionId.New(), DecisionId.New(), AchievementGameContracts.ClaimAction, arguments, ObservationId.New(),
            new ProjectionRevision(1), [new Precondition(AchievementGameContracts.PreconditionContract, arguments)],
            AchievementGameValues.CreateExpectedEffects(taskId),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, AchievementGameStateMapper.ToGameState(baseline)),
            ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }

    private static StateProjection Projection(AchievementSnapshot snapshot) =>
        new(new ProjectionRevision(2), new RemotePosition("mygarden.sync", "p2"), null, ObservationId.New(),
            ConsistencyStatus.Consistent, AchievementGameStateMapper.ToGameState(snapshot), null);

    private static ObservationRecord ObservationFor(ActionId? actionId, AchievementSnapshot snapshot) =>
        new(ObservationId.New(), 1, AchievementGameContracts.Source, null, actionId, Now, AchievementGameContracts.ProtocolVersion,
            new RemotePosition("mygarden.sync", "p3"), new RawPayload(AchievementGameContracts.PayloadContentType, []),
            AchievementGameContracts.Normalizer, AchievementGameContracts.StateSchema,
            [new FullSnapshot(AchievementGameStateMapper.ToGameState(snapshot))], ObservationProcessingStatus.Applied, null);

    private static VerificationContext Context(ActionRecord action, AchievementSnapshot current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);
}
