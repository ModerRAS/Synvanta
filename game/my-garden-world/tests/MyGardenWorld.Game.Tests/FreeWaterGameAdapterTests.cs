using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Game.FreeWater;
using MyGardenWorld.Rules.GardenWater;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterGameAdapterTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("free-water-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly UtcInstant Now = new(DateTimeOffset.Parse("2026-12-31T03:30:00Z", CultureInfo.InvariantCulture));
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long Previous = Unix("2026-12-30T03:30:00Z");
    private static readonly long Today = Unix("2026-12-31T03:30:00Z");
    private static readonly FreeWaterGamePolicy Policy = new(true, 16, [new FreeWaterWindow(11, 14)]);
    private static FreeWaterGameSnapshot Before(long water = 10, long? rTime = null, params int[] idx) => new(water, rTime ?? Previous, idx);
    private static string Json(FreeWaterGameSnapshot s) => "{\"freeWater\":{\"rTime\":" + s.RTimeUnixMs.ToString(CultureInfo.InvariantCulture) + ",\"recvIdx\":[" + string.Join(',', s.ReceivedIndices) + "]},\"$usrTot\":{\"data\":{\"bag\":{\"7\":" + s.AuthoritativeWater.ToString(CultureInfo.InvariantCulture) + "}}}}";
    private sealed class FixedClock(UtcInstant now) : IClock
    {
        public UtcInstant UtcNow => now;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private static RawObservationEnvelope Envelope(string json) => new(FreeWaterGameContracts.Source, FreeWaterGameContracts.ProtocolVersion, null, null,
        new RemotePosition("mygarden.sync", "fw1"), new RawPayload(FreeWaterGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
    private static ActionRecord ActionFor(FreeWaterGameSnapshot baseline, int idx = 0)
    {
        var args = FreeWaterGameValues.CreateArguments(idx);
        return new ActionRecord(ActionId.New(), DecisionId.New(), FreeWaterGameContracts.RecvAction, args, ObservationId.New(), new ProjectionRevision(1),
            [new Precondition(FreeWaterGameContracts.PreconditionContract, args)], FreeWaterGameValues.CreateExpectedEffects(baseline.AuthoritativeWater, idx),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, FreeWaterGameStateMapper.ToGameState(baseline)), ActionStatus.AwaitingObservation,
            null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }
    private static StateProjection Projection(FreeWaterGameSnapshot snapshot, ConsistencyStatus consistency = ConsistencyStatus.Consistent) => new(
        new ProjectionRevision(2), new RemotePosition("mygarden.sync", "fw2"), null, ObservationId.New(), consistency,
        FreeWaterGameStateMapper.ToGameState(snapshot), null);
    private static ObservationRecord ObservationFor(ActionId? actionId, FreeWaterGameSnapshot snapshot) => new(ObservationId.New(), 1,
        FreeWaterGameContracts.Source, null, actionId, Now, FreeWaterGameContracts.ProtocolVersion, new RemotePosition("mygarden.sync", "fw3"),
        new RawPayload(FreeWaterGameContracts.PayloadContentType, []), FreeWaterGameContracts.Normalizer, FreeWaterGameContracts.StateSchema,
        [new FullSnapshot(FreeWaterGameStateMapper.ToGameState(snapshot))], ObservationProcessingStatus.Applied, null);
    private static VerificationContext Context(ActionRecord action, FreeWaterGameSnapshot current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);

    [Fact]
    public void Normalizer_requires_known_authority_and_consistent_explicit_raw_ledger()
    {
        var normalizer = new FreeWaterObservationNormalizer();
        var normalized = normalizer.Normalize(Envelope(Json(Before(idx: 2))));
        var full = Assert.IsType<FullSnapshot>(Assert.Single(normalized.Updates));
        Assert.True(FreeWaterGameStateMapper.TryToSnapshot(full.State, out var snapshot));
        Assert.Equal(10, snapshot.AuthoritativeWater); Assert.Equal(Previous, snapshot.RTimeUnixMs); Assert.Equal([2], snapshot.ReceivedIndices);
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"freeWater":{"rTime":1798687800000,"recvIdx":[]}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"$usrTot":{"data":{"bag":{"7":10}}},"freeWater":{"rTime":"2026-12-30T03:30:00","recvIdx":[]}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"$usrTot":{"data":{"bag":{"7":10}}},"freeWater":{"rTime":1798687800000,"recvIdx":[-1]}}""")));
        var same = """{"freeWater":{"rTime":1798687800000,"recvIdx":[]},"freeWaterTot":{"freeWater":{"rTime":1798687800000,"recvIdx":[1]}},"$usrTot":{"data":{"bag":{"7":10}}}}""";
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(same)));
    }

    [Fact]
    public void Catalog_allows_only_one_nonnegative_idx_and_matching_expected_effect_contract()
    {
        var catalog = new FreeWaterActionCatalog();
        Assert.True(catalog.TryGet(FreeWaterGameContracts.RecvAction, out _));
        Assert.False(catalog.TryGet(new ActionType("gs.freeWater.refresh"), out _));
        var args = FreeWaterGameValues.CreateArguments(0);
        Assert.True(catalog.TryValidateParameters(FreeWaterGameContracts.RecvAction, args, out _));
        Assert.True(catalog.TryValidateExpectedEffects(FreeWaterGameContracts.RecvAction, FreeWaterGameValues.CreateExpectedEffects(10, 0), out _));
        var extra = new DomainObject(FreeWaterGameContracts.ArgumentContract, new ObjectValue([new DomainField("idx", new IntegerValue(0)), new DomainField("count", new IntegerValue(1))]));
        Assert.False(catalog.TryValidateParameters(FreeWaterGameContracts.RecvAction, extra, out _));
        Assert.False(catalog.TryValidateParameters(FreeWaterGameContracts.RecvAction, new DomainObject(FreeWaterGameContracts.ArgumentContract, new ObjectValue([new DomainField("idx", new IntegerValue(-1))])), out _));
        Assert.False(catalog.TryValidateExpectedEffects(FreeWaterGameContracts.RecvAction, new ExpectedEffects(FreeWaterGameContracts.EffectContract, []), out _));
    }

    [Fact]
    public async Task Strategy_proposes_only_ready_slot_and_precondition_recomputes_window_disabled_and_authority_threshold()
    {
        var strategy = new FreeWaterStrategy(Policy, Utc8);
        var baseline = Before();
        var context = new StrategyContext(Projection(baseline), Now, DeterministicSeed: 0);
        var proposals = await strategy.ProposeAsync(context);
        var proposal = Assert.Single(proposals);
        Assert.Equal(FreeWaterGameContracts.RecvAction, proposal.ActionType);
        Assert.True(FreeWaterGameValues.TryReadArguments(proposal.Parameters, out var idx, out _)); Assert.Equal(0, idx);
        Assert.True(FreeWaterGameValues.TryReadExpectedEffects(proposal.ExpectedEffects, out var before, out var expectedIdx, out _)); Assert.Equal(10, before); Assert.Equal(0, expectedIdx);
        var precondition = new FreeWaterPreconditionEvaluator(Policy, Utc8, new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Satisfied, precondition.Evaluate(proposal.Parameters, Projection(baseline)).Status);
        Assert.Equal(PreconditionStatus.Unsatisfied, precondition.Evaluate(proposal.Parameters, Projection(Before(water: 16))).Status);
        Assert.Equal(PreconditionStatus.Unsatisfied, precondition.Evaluate(proposal.Parameters, Projection(Before(rTime: Today, idx: 0))).Status);
        var disabled = new FreeWaterPreconditionEvaluator(Policy with { Enabled = false }, Utc8, new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Evaluate(proposal.Parameters, Projection(baseline)).Status);
        var outside = new FreeWaterPreconditionEvaluator(Policy, Utc8, new FixedClock(new UtcInstant(Now.Value.AddHours(-1))));
        Assert.Equal(PreconditionStatus.Unsatisfied, outside.Evaluate(proposal.Parameters, Projection(baseline)).Status);
        Assert.Equal(PreconditionStatus.Unknown, precondition.Evaluate(proposal.Parameters, Projection(baseline, ConsistencyStatus.RecalibrationRequired)).Status);
    }

    [Fact]
    public void Verifier_accepts_linked_increase_or_same_day_mark_but_never_unlinked_or_other_day_mark()
    {
        var baseline = Before();
        var action = ActionFor(baseline);
        var verifier = new FreeWaterVerifier(Policy, Utc8);
        var increased = baseline with { AuthoritativeWater = 11, RTimeUnixMs = Today };
        var confirmed = verifier.Evaluate(Context(action, increased, [ObservationFor(action.Id, increased)]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);
        var markedOnly = baseline with { RTimeUnixMs = Today, ReceivedIndices = [0] };
        Assert.Equal(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, markedOnly, [ObservationFor(action.Id, markedOnly)])).Verdict);
        var unlinked = verifier.Evaluate(Context(action, increased, [ObservationFor(null, increased)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unlinked.Verdict);
        Assert.Equal(CausalityAssessment.Unproven, unlinked.Causality);
        var nextDay = baseline with { RTimeUnixMs = Unix("2026-12-31T18:00:00Z"), ReceivedIndices = [0] };
        var notEvidence = verifier.Evaluate(Context(action, nextDay, [ObservationFor(action.Id, nextDay)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, notEvidence.Verdict);
        Assert.Equal(EffectObservation.NotObserved, notEvidence.ObservedEffects);
        var wrongExpected = FreeWaterGameValues.CreateExpectedEffects(9, 0);
        var wrongAction = action with { ExpectedEffects = wrongExpected };
        Assert.Equal(VerificationVerdict.Indeterminate, verifier.Evaluate(Context(wrongAction, increased, [ObservationFor(wrongAction.Id, increased)])).Verdict);
        Assert.Equal([FreeWaterGameContracts.WaterPath, FreeWaterGameContracts.RTimePath, FreeWaterGameContracts.RecvIdxPath], verifier.DeclareAffectedPaths(action));
    }
}
