using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeGameAdapterTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly UtcInstant Now = new(DateTimeOffset.Parse("2026-12-31T16:30:00Z", CultureInfo.InvariantCulture));
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long Previous = Unix("2026-12-31T15:00:00Z");
    private static readonly long After = Unix("2026-12-31T16:05:00Z");
    private const string ExpectedDay = "2027-01-01";

    private sealed class FixedClock(UtcInstant now) : IClock
    {
        public UtcInstant UtcNow => now;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static RawObservationEnvelope Envelope(string json) =>
        new(PearlDailyFreeGameContracts.Source, PearlDailyFreeGameContracts.ProtocolVersion, null, null,
            new RemotePosition("mygarden.sync", "p1"), new RawPayload(PearlDailyFreeGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));

    private static ActionRecord ActionFor(long? baselineDate = null, string expectedDay = ExpectedDay)
    {
        var previous = baselineDate ?? Previous;
        var args = PearlDailyFreeGameValues.CreateArguments();
        var baseline = PearlDailyFreeGameStateMapper.ToGameState(previous);
        return new ActionRecord(ActionId.New(), DecisionId.New(), PearlDailyFreeGameContracts.ClaimAction, args,
            ObservationId.New(), new ProjectionRevision(1), [new Precondition(PearlDailyFreeGameContracts.PreconditionContract, args)],
            PearlDailyFreeGameValues.CreateExpectedEffects(previous, expectedDay),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, baseline), ActionStatus.AwaitingObservation,
            null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }

    private static StateProjection Projection(long dateMs) => new(new ProjectionRevision(2), new RemotePosition("mygarden.sync", "p2"),
        null, ObservationId.New(), ConsistencyStatus.Consistent, PearlDailyFreeGameStateMapper.ToGameState(dateMs), null);

    private static ObservationRecord ObservationFor(ActionId? actionId, long dateMs) => new(ObservationId.New(), 1,
        PearlDailyFreeGameContracts.Source, null, actionId, Now, PearlDailyFreeGameContracts.ProtocolVersion,
        new RemotePosition("mygarden.sync", "p3"), new RawPayload(PearlDailyFreeGameContracts.PayloadContentType, []),
        PearlDailyFreeGameContracts.Normalizer, PearlDailyFreeGameContracts.StateSchema,
        [new FullSnapshot(PearlDailyFreeGameStateMapper.ToGameState(dateMs))], ObservationProcessingStatus.Applied, null);

    private static VerificationContext Context(ActionRecord action, long current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);

    [Fact]
    public void Normalizer_accepts_only_canonical_explicit_date_and_rejects_unknown_shapes_or_timezone()
    {
        var normalizer = new PearlDailyFreeObservationNormalizer();
        var ok = normalizer.Normalize(Envelope("""{"pearlTot":{"pearl":{"recvDailyDate":"2026-12-31T15:00:00Z"}}}"""));
        var update = Assert.IsType<FullSnapshot>(Assert.Single(ok.Updates));
        Assert.True(PearlDailyFreeGameStateMapper.TryToSnapshot(update.State, out var snapshot));
        Assert.Equal(Previous, snapshot.RecvDailyDateUnixMs);

        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"pearlTot":{"pearl":{"recvDailyDate":"2026-12-31T23:00:00"}}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"pearlTot":{"pearl":{}}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"pearlTot":[]}"""))

        );
    }

    [Fact]
    public void Catalog_admits_only_empty_daily_free_arguments_and_rejects_extra_fields_or_other_actions()
    {
        var catalog = new PearlDailyFreeActionCatalog();
        Assert.True(catalog.TryGet(PearlDailyFreeGameContracts.ClaimAction, out _));
        Assert.False(catalog.TryGet(new ActionType("gs.pearl.refresh"), out _));
        Assert.True(catalog.TryValidateParameters(PearlDailyFreeGameContracts.ClaimAction, PearlDailyFreeGameValues.CreateArguments(), out _));
        Assert.True(catalog.TryValidateExpectedEffects(PearlDailyFreeGameContracts.ClaimAction, PearlDailyFreeGameValues.CreateExpectedEffects(Previous, ExpectedDay), out _));
        var extra = new DomainObject(PearlDailyFreeGameContracts.ArgumentContract, new ObjectValue([new DomainField("mode", new IntegerValue(1))]));
        Assert.False(catalog.TryValidateParameters(PearlDailyFreeGameContracts.ClaimAction, extra, out _));
        var wrong = new ExpectedEffects(PearlDailyFreeGameContracts.EffectContract, []);
        Assert.False(catalog.TryValidateExpectedEffects(PearlDailyFreeGameContracts.ClaimAction, wrong, out _));
    }

    [Fact]
    public void Precondition_recomputes_with_injected_clock_and_timezone_and_rejects_disabled_or_same_day()
    {
        var works = new PearlDailyFreePreconditionEvaluator(new PearlDailyFreePolicy(true), Utc8, new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Satisfied, works.Evaluate(PearlDailyFreeGameValues.CreateArguments(), Projection(Previous)).Status);
        var sameDay = Unix("2026-12-31T16:05:00Z");
        Assert.Equal(PreconditionStatus.Unsatisfied, works.Evaluate(PearlDailyFreeGameValues.CreateArguments(), Projection(sameDay)).Status);
        var disabled = new PearlDailyFreePreconditionEvaluator(new PearlDailyFreePolicy(false), Utc8, new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Evaluate(PearlDailyFreeGameValues.CreateArguments(), Projection(Previous)).Status);
    }

    [Fact]
    public void Verifier_confirms_only_linked_snapshot_advancing_into_planned_local_day_never_same_day_or_unlinked()
    {
        var action = ActionFor();
        var verifier = new PearlDailyFreeVerifier(Utc8);
        var confirmed = verifier.Evaluate(Context(action, After, [ObservationFor(action.Id, After)]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(confirmed.Proofs).Kind);

        var unlinked = verifier.Evaluate(Context(action, After, [ObservationFor(null, After)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unlinked.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, unlinked.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, unlinked.Causality);

        var unchanged = verifier.Evaluate(Context(action, Previous, [ObservationFor(action.Id, Previous)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unchanged.Verdict);
        Assert.Equal(EffectObservation.NotObserved, unchanged.ObservedEffects);

        var nextLocalDay = Unix("2027-01-01T16:05:00Z");
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, nextLocalDay, [ObservationFor(action.Id, nextLocalDay)])).Verdict);
        var wrongBaseline = ActionFor(Previous, "2026-12-31");
        Assert.Equal(VerificationVerdict.Indeterminate, verifier.Evaluate(Context(wrongBaseline, After, [ObservationFor(wrongBaseline.Id, After)])).Verdict);
    }
}
