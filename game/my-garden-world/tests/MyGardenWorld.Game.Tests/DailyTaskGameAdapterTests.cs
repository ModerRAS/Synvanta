using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Game.DailyTasks;
using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class DailyTaskGameAdapterTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    private static readonly long NoonMs = Now.Value.ToUnixTimeMilliseconds();

    private static DailyTaskSnapshot Snapshot(bool claimed = false, double score = 35, long? uTime = null, double target = 500) => new(
        new Dictionary<long, DailyTaskMapEntry>
        {
            [40001] = new(40001, target, 40001, claimed ? 3 : 1, null),
            [30060001] = new(30060001, 30, null, 1, null),
        },
        new Dictionary<long, double> { [4] = 500, [3006] = 30 },
        claimed ? new HashSet<long> { 4 } : new HashSet<long>(),
        score,
        uTime ?? NoonMs);

    private static DailyTaskSnapshot SnapshotWithStatus(long status) => Snapshot() with
    {
        TaskMap = new Dictionary<long, DailyTaskMapEntry>
        {
            [40001] = new(40001, 500, 40001, status, null),
            [30060001] = new(30060001, 30, null, 1, null),
        },
    };

    [Fact]
    public void Normalizer_projects_canonical_snapshot_and_drops_only_bad_task_entries_while_rejecting_shared_ledger_errors()
    {
        var snapshot = Snapshot(claimed: true);
        var state = DailyTaskGameStateMapper.ToGameState(snapshot);
        Assert.True(DailyTaskGameStateMapper.TryToSnapshot(state, out var roundTrip));
        Assert.Equal(snapshot.RefreshUnixMs, roundTrip.RefreshUnixMs);
        Assert.Equal(snapshot.Progress[4], roundTrip.Progress[4]);
        Assert.Equal([4L], roundTrip.RecvMapKeys);
        Assert.Equal(35d, roundTrip.StateScore);
        Assert.Equal(3, roundTrip.TaskMap[40001].Status);
        var normalized = new DailyTaskObservationNormalizer().Normalize(Envelope(DailyTaskGameStateMapper.ToSyncValue(roundTrip).ToJsonString()));
        Assert.Equal(DailyTaskGameContracts.StateSchema, normalized.Schema);
        Assert.Equal(DailyTaskGameContracts.Normalizer, normalized.Normalizer);
        var update = Assert.IsType<FullSnapshot>(Assert.Single(normalized.Updates));
        Assert.True(DailyTaskGameStateMapper.TryToSnapshot(update.State, out var normalizedSnapshot));
        Assert.True(normalizedSnapshot.RecvMapKeys.Contains(4));

        var invalidTask = DailyTaskGameStateMapper.ToSyncValue(Snapshot());
        ((JsonObject)((JsonObject)((JsonObject)invalidTask["taskTot"]!)["dly"]!)["taskMap"]!).Remove("40001");
        ((JsonObject)((JsonObject)((JsonObject)invalidTask["taskTot"]!)["dly"]!)["taskMap"]!)["40001"] = new JsonObject { ["targetCnt"] = "500" };
        var filtered = new DailyTaskObservationNormalizer().Normalize(Envelope(invalidTask.ToJsonString()));
        var filteredUpdate = Assert.IsType<FullSnapshot>(Assert.Single(filtered.Updates));
        Assert.True(DailyTaskGameStateMapper.TryToSnapshot(filteredUpdate.State, out var filteredSnapshot));
        Assert.False(filteredSnapshot.TaskMap.ContainsKey(40001));

        var malformed = DailyTaskGameStateMapper.ToSyncValue(Snapshot());
        ((JsonObject)((JsonObject)((JsonObject)malformed["taskTot"]!)["dly"]!)["progress"]!)["4"] = "500";
        Assert.Throws<NormalizationException>(() => new DailyTaskObservationNormalizer().Normalize(Envelope(malformed.ToJsonString())));
    }

    [Fact]
    public void Catalog_accepts_only_positive_task_id_and_well_formed_expected_effect()
    {
        var catalog = new DailyTaskActionCatalog();
        Assert.True(catalog.TryGet(DailyTaskGameContracts.ClaimAction, out _));
        Assert.False(catalog.TryGet(new ActionType("gs.taskDly.enter"), out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.dailytask.recvBox"), out _));
        Assert.True(catalog.TryValidateParameters(DailyTaskGameContracts.ClaimAction, DailyTaskGameValues.CreateArguments(40001), out _));
        Assert.True(catalog.TryValidateExpectedEffects(DailyTaskGameContracts.ClaimAction, DailyTaskGameValues.CreateExpectedEffects(40001, 4, 500), out _));
        var invalidId = new DomainObject(DailyTaskGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("taskId", new IntegerValue(0))]));
        Assert.False(catalog.TryValidateParameters(DailyTaskGameContracts.ClaimAction, invalidId, out _));
        var extra = new DomainObject(DailyTaskGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("taskId", new IntegerValue(40001)), new DomainField("boxIdx", new IntegerValue(0))]));
        Assert.False(catalog.TryValidateParameters(DailyTaskGameContracts.ClaimAction, extra, out _));
        var wrongKind = new ExpectedEffects(DailyTaskGameContracts.EffectContract,
            [new ExpectedEffect("mygarden.dailytask.other", DailyTaskGameValues.CreateExpectedEffects(40001, 4, 500).Effects[0].Arguments)]);
        Assert.False(catalog.TryValidateExpectedEffects(DailyTaskGameContracts.ClaimAction, wrongKind, out _));
    }

    [Fact]
    public void Verifier_confirms_only_same_action_same_business_day_recvmap_evidence_with_valid_task_ledger()
    {
        var baseline = Snapshot();
        var claimed = Snapshot(claimed: true, score: 50);
        var action = ActionRecordFor(baseline, 40001, 4, 500);
        var verifier = new DailyTaskVerifier(Utc);

        var confirmed = verifier.Evaluate(Context(action, claimed, [ObservationFor(action.Id, claimed)]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);

        var unrelated = verifier.Evaluate(Context(action, claimed, [ObservationFor(actionId: null, claimed)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unrelated.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, unrelated.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, unrelated.Causality);

        var scoreOnly = Snapshot(score: 999);
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, scoreOnly, [ObservationFor(action.Id, scoreOnly)])).Verdict);
        var wrongKey = Snapshot() with { RecvMapKeys = new HashSet<long> { 3006 } };
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, wrongKey, [ObservationFor(action.Id, wrongKey)])).Verdict);
        var changedTarget = Snapshot(claimed: true, target: 499);
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, changedTarget, [ObservationFor(action.Id, changedTarget)])).Verdict);
        var status2 = SnapshotWithStatus(2) with { RecvMapKeys = new HashSet<long> { 4 } };
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, status2, [ObservationFor(action.Id, status2)])).Verdict);
        var nextDay = Snapshot(claimed: true, uTime: NoonMs + 24 * 60 * 60 * 1000);
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, nextDay, [ObservationFor(action.Id, nextDay)])).Verdict);
    }

    private static RawObservationEnvelope Envelope(string json) =>
        new(DailyTaskGameContracts.Source, DailyTaskGameContracts.ProtocolVersion, null, null,
            new RemotePosition("mygarden.sync", "p1"),
            new RawPayload(DailyTaskGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));

    private static ActionRecord ActionRecordFor(DailyTaskSnapshot baseline, long taskId, long type, double target)
    {
        var arguments = DailyTaskGameValues.CreateArguments(taskId);
        return new ActionRecord(
            ActionId.New(), DecisionId.New(), DailyTaskGameContracts.ClaimAction, arguments, ObservationId.New(),
            new ProjectionRevision(1), [new Precondition(DailyTaskGameContracts.PreconditionContract, arguments)],
            DailyTaskGameValues.CreateExpectedEffects(taskId, type, target),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, DailyTaskGameStateMapper.ToGameState(baseline)),
            ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }

    private static StateProjection Projection(DailyTaskSnapshot snapshot) =>
        new(new ProjectionRevision(2), new RemotePosition("mygarden.sync", "p2"), null, ObservationId.New(),
            ConsistencyStatus.Consistent, DailyTaskGameStateMapper.ToGameState(snapshot), null);

    private static ObservationRecord ObservationFor(ActionId? actionId, DailyTaskSnapshot snapshot) =>
        new(ObservationId.New(), 1, DailyTaskGameContracts.Source, null, actionId, Now, DailyTaskGameContracts.ProtocolVersion,
            new RemotePosition("mygarden.sync", "p3"), new RawPayload(DailyTaskGameContracts.PayloadContentType, []),
            DailyTaskGameContracts.Normalizer, DailyTaskGameContracts.StateSchema,
            [new FullSnapshot(DailyTaskGameStateMapper.ToGameState(snapshot))], ObservationProcessingStatus.Applied, null);

    private static VerificationContext Context(ActionRecord action, DailyTaskSnapshot current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);
}
