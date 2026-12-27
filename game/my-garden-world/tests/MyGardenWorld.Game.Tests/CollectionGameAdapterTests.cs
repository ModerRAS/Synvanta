using System.Text;
using MyGardenWorld.Game.Collection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class CollectionGameAdapterTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
    private const string ValidSync = """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":[120001]},"13":{"exp":30,"recvIds":[130001]}}}}""";

    [Fact]
    public void Normalizer_maps_three_complete_lines_and_rejects_untrusted_or_malformed_maps()
    {
        var normalizer = new CollectionObservationNormalizer();
        var result = normalizer.Normalize(Envelope(ValidSync));
        Assert.Equal(CollectionGameContracts.StateSchema, result.Schema);
        Assert.Equal(CollectionGameContracts.Normalizer, result.Normalizer);
        var update = Assert.IsType<FullSnapshot>(Assert.Single(result.Updates));
        Assert.True(CollectionGameStateMapper.TryToSnapshot(update.State, out var snapshot));
        Assert.Equal(25d, snapshot.Line(11).Exp);
        Assert.Empty(snapshot.Line(11).RecvIds);
        Assert.Equal([120001L], snapshot.Line(12).RecvIds);
        Assert.True(CollectionGameStateMapper.TryFromSync(CollectionGameStateMapper.ToSyncValue(snapshot), out var roundTrip));
        Assert.Equal(snapshot.Lines.Keys, roundTrip.Lines.Keys);
        Assert.Equal(snapshot.Line(11).RecvIds, roundTrip.Line(11).RecvIds);
        Assert.Equal(snapshot.Line(12).Exp, roundTrip.Line(12).Exp);
        Assert.Equal(snapshot.Line(13).RecvIds, roundTrip.Line(13).RecvIds);

        foreach (var invalid in new[]
        {
            """{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":[]},"13":{"exp":30,"recvIds":[]}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":[]}}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":"10","recvIds":[]},"13":{"exp":30,"recvIds":[]}}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":-1,"recvIds":[]},"13":{"exp":30,"recvIds":[]}}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":"120001"},"13":{"exp":30,"recvIds":[]}}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":[120001,120001]},"13":{"exp":30,"recvIds":[]}}}}""",
            """{"collectRwdTot":{"rwdMap":{"11":{"exp":25,"recvIds":[]},"12":{"exp":10,"recvIds":[]},"13":{"exp":30,"recvIds":[]}}},"$collectRwdTot":{"rwdMap":{}}}""",
        })
        {
            Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(invalid)));
        }
    }

    [Fact]
    public void Catalog_admits_only_one_supported_type_and_nonempty_unique_candidate_evidence()
    {
        var catalog = new CollectionActionCatalog();
        Assert.True(catalog.TryGet(CollectionGameContracts.ClaimAction, out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.collection.other"), out _));
        Assert.True(catalog.TryValidateParameters(CollectionGameContracts.ClaimAction, CollectionGameValues.CreateArguments(11), out _));
        Assert.True(catalog.TryValidateExpectedEffects(CollectionGameContracts.ClaimAction,
            CollectionGameValues.CreateExpectedEffects(11, [110001, 110002]), out _));

        var invalidType = new DomainObject(CollectionGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("type", new IntegerValue(14))]));
        Assert.False(catalog.TryValidateParameters(CollectionGameContracts.ClaimAction, invalidType, out _));
        var extra = new DomainObject(CollectionGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("type", new IntegerValue(11)), new DomainField("tierId", new IntegerValue(110001))]));
        Assert.False(catalog.TryValidateParameters(CollectionGameContracts.ClaimAction, extra, out _));
        var wrongKind = new ExpectedEffects(CollectionGameContracts.EffectContract,
            [new ExpectedEffect("mygarden.collection.other", CollectionGameValues.CreateExpectedEffects(11, [110001]).Effects[0].Arguments)]);
        Assert.False(catalog.TryValidateExpectedEffects(CollectionGameContracts.ClaimAction, wrongKind, out _));
    }

    [Fact]
    public void Verifier_confirms_only_new_same_line_candidate_evidence_in_a_correlated_snapshot()
    {
        var baseline = Snapshot(recv11: [], recv12: [120001], recv13: [130001]);
        var current = Snapshot(recv11: [110001], recv12: [120001], recv13: [130001]);
        var action = ActionRecordFor(baseline, 11, [110001]);
        var verifier = new CollectionVerifier();

        var confirmed = verifier.Evaluate(Context(action, current, [ObservationFor(action.Id, current)]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);

        var unrelated = verifier.Evaluate(Context(action, current, [ObservationFor(actionId: null, current)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unrelated.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, unrelated.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, unrelated.Causality);

        var unchanged = verifier.Evaluate(Context(action, baseline, [ObservationFor(action.Id, baseline)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, unchanged.Verdict);
        var unrelatedId = Snapshot(recv11: [999999], recv12: [120001], recv13: [130001]);
        var unrelatedCurrent = verifier.Evaluate(Context(action, unrelatedId, [ObservationFor(action.Id, unrelatedId)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, unrelatedCurrent.Verdict);
        var wrongLine = Snapshot(recv11: [], recv12: [120001, 120002], recv13: [130001]);
        var wrongLineCurrent = verifier.Evaluate(Context(action, wrongLine, [ObservationFor(action.Id, wrongLine)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, wrongLineCurrent.Verdict);

        var withPrior = Snapshot(recv11: [110000], recv12: [120001], recv13: [130001]);
        var removedPrior = Snapshot(recv11: [110001], recv12: [120001], recv13: [130001]);
        var removedAction = ActionRecordFor(withPrior, 11, [110001]);
        var removed = verifier.Evaluate(Context(removedAction, removedPrior, [ObservationFor(removedAction.Id, removedPrior)]));
        Assert.NotEqual(VerificationVerdict.Confirmed, removed.Verdict);
    }

    private static CollectionSnapshot Snapshot(long[] recv11, long[] recv12, long[] recv13) => new(
        new Dictionary<long, CollectionLineState>
        {
            [11] = new(25, recv11),
            [12] = new(10, recv12),
            [13] = new(30, recv13),
        });

    private static RawObservationEnvelope Envelope(string json) =>
        new(CollectionGameContracts.Source, CollectionGameContracts.ProtocolVersion, null, null,
            new RemotePosition("mygarden.sync", "p1"),
            new RawPayload(CollectionGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));

    private static ActionRecord ActionRecordFor(CollectionSnapshot baseline, long type, IReadOnlyList<long> candidateIds)
    {
        var arguments = CollectionGameValues.CreateArguments(type);
        return new ActionRecord(
            ActionId.New(), DecisionId.New(), CollectionGameContracts.ClaimAction, arguments, ObservationId.New(),
            new ProjectionRevision(1), [new Precondition(CollectionGameContracts.PreconditionContract, arguments)],
            CollectionGameValues.CreateExpectedEffects(type, candidateIds),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, CollectionGameStateMapper.ToGameState(baseline)),
            ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }

    private static StateProjection Projection(CollectionSnapshot snapshot) =>
        new(new ProjectionRevision(2), new RemotePosition("mygarden.sync", "p2"), null, ObservationId.New(),
            ConsistencyStatus.Consistent, CollectionGameStateMapper.ToGameState(snapshot), null);

    private static ObservationRecord ObservationFor(ActionId? actionId, CollectionSnapshot snapshot) =>
        new(ObservationId.New(), 1, CollectionGameContracts.Source, null, actionId, Now, CollectionGameContracts.ProtocolVersion,
            new RemotePosition("mygarden.sync", "p3"), new RawPayload(CollectionGameContracts.PayloadContentType, []),
            CollectionGameContracts.Normalizer, CollectionGameContracts.StateSchema,
            [new FullSnapshot(CollectionGameStateMapper.ToGameState(snapshot))], ObservationProcessingStatus.Applied, null);

    private static VerificationContext Context(ActionRecord action, CollectionSnapshot current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);
}
