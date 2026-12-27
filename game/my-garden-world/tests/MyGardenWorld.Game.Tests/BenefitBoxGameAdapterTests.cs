using System.Text;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxGameAdapterTests
{
    private static readonly long ResetMs = 1_700_000_000_000L;
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(ResetMs + 150_000L));
    private sealed class FixedClock(UtcInstant now) : IClock
    { public UtcInstant UtcNow => now; public Task DelayAsync(TimeSpan d, CancellationToken t = default) => Task.CompletedTask; }
    private static BenefitBoxConfig Config() => BenefitBoxConfigReader.Create([new System.Text.Json.Nodes.JsonObject { ["id"] = -1, ["$boxMax"] = 4, ["$boxCd"] = 60 }]);
    private static BenefitBoxLedgerSnapshot Snapshot(long draw = 2, long? reset = null) => new(draw, reset ?? ResetMs);
    private static RawObservationEnvelope Envelope(string json) => new(BenefitBoxGameContracts.Source, BenefitBoxGameContracts.ProtocolVersion, null, null,
        new RemotePosition("mygarden.sync", "p1"), new RawPayload(BenefitBoxGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
    private static ActionRecord ActionFor(long? baselineDraw = null, long? baselineResetMs = null)
    {
        var draw = baselineDraw ?? 2;
        var baselineReset = baselineResetMs ?? ResetMs;
        var args = BenefitBoxGameValues.CreateArguments();
        return new ActionRecord(ActionId.New(), DecisionId.New(), BenefitBoxGameContracts.DrawAction, args, ObservationId.New(),
            new ProjectionRevision(1), [new Precondition(BenefitBoxGameContracts.PreconditionContract, args)],
            BenefitBoxGameValues.CreateExpectedEffects(draw, baselineReset),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, BenefitBoxGameStateMapper.ToGameState(Snapshot(draw, baselineReset))),
            ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);
    }
    private static StateProjection Projection(BenefitBoxLedgerSnapshot snapshot) => new(new ProjectionRevision(2), new RemotePosition("mygarden.sync", "p2"),
        null, ObservationId.New(), ConsistencyStatus.Consistent, BenefitBoxGameStateMapper.ToGameState(snapshot), null);
    private static ObservationRecord ObservationFor(ActionId? actionId, BenefitBoxLedgerSnapshot snapshot) => new(ObservationId.New(), 1,
        BenefitBoxGameContracts.Source, null, actionId, Now, BenefitBoxGameContracts.ProtocolVersion,
        new RemotePosition("mygarden.sync", "p3"), new RawPayload(BenefitBoxGameContracts.PayloadContentType, []),
        BenefitBoxGameContracts.Normalizer, BenefitBoxGameContracts.StateSchema,
        [new FullSnapshot(BenefitBoxGameStateMapper.ToGameState(snapshot))], ObservationProcessingStatus.Applied, null);
    private static VerificationContext Context(ActionRecord action, BenefitBoxLedgerSnapshot current, IReadOnlyList<ObservationRecord> observations) =>
        new(action, action.Baseline, Projection(current), observations, [], Now, DeadlineReached: false);

    [Fact]
    public void Normalizer_projects_only_complete_canonical_ledger_and_rejects_malformed_or_alias_only_payloads()
    {
        var normalizer = new BenefitBoxObservationNormalizer();
        var ok = normalizer.Normalize(Envelope("""{"benefitBoxTot":{"benefitBox":{"drawCnt":2,"resetCntTime":1700000000000}}}"""));
        Assert.True(BenefitBoxGameStateMapper.TryToSnapshot(Assert.IsType<FullSnapshot>(Assert.Single(ok.Updates)).State, out var snapshot));
        Assert.Equal(Snapshot(), snapshot);
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"$benefitBoxTot":{"benefitBox":{"drawCnt":2,"resetCntTime":1700000000000}}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"benefitBoxTot":{"benefitBox":{"drawCnt":-1,"resetCntTime":1700000000000}}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"benefitBoxTot":{"benefitBox":{"drawCnt":2}}}""")));
    }

    [Fact]
    public void Catalog_admits_only_empty_draw_arguments_and_well_formed_baseline_effect()
    {
        var catalog = new BenefitBoxActionCatalog();
        Assert.True(catalog.TryGet(BenefitBoxGameContracts.DrawAction, out _));
        Assert.False(catalog.TryGet(new ActionType("gs.shopGiftbag.enter"), out _));
        Assert.True(catalog.TryValidateParameters(BenefitBoxGameContracts.DrawAction, BenefitBoxGameValues.CreateArguments(), out _));
        Assert.True(catalog.TryValidateExpectedEffects(BenefitBoxGameContracts.DrawAction, BenefitBoxGameValues.CreateExpectedEffects(2, ResetMs), out _));
        var extra = new DomainObject(BenefitBoxGameContracts.ArgumentContract, new ObjectValue([new DomainField("count", new IntegerValue(1))]));
        Assert.False(catalog.TryValidateParameters(BenefitBoxGameContracts.DrawAction, extra, out _));
        Assert.False(catalog.TryValidateExpectedEffects(BenefitBoxGameContracts.DrawAction, new ExpectedEffects(BenefitBoxGameContracts.EffectContract, []), out _));
    }

    [Fact]
    public void Precondition_is_default_disabled_clock_driven_and_refuses_accrual_without_known_raw_box()
    {
        var args = BenefitBoxGameValues.CreateArguments();
        var enabled = new BenefitBoxPreconditionEvaluator(Config(), new BenefitBoxClaimPolicy(true), new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Satisfied, enabled.Evaluate(args, Projection(Snapshot(2))).Status);
        var accruedOnly = new BenefitBoxLedgerSnapshot(0, ResetMs);
        Assert.Equal(2, BenefitBoxStatusReader.Read(BenefitBoxStatusReader.ToSyncValue(accruedOnly), Config(), Now.Value.ToUnixTimeMilliseconds()).AvailableCount);
        Assert.Equal(PreconditionStatus.Unsatisfied, enabled.Evaluate(args, Projection(accruedOnly)).Status);
        var disabled = new BenefitBoxPreconditionEvaluator(Config(), new BenefitBoxClaimPolicy(false), new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Evaluate(args, Projection(Snapshot())).Status);
        var invalidBudget = new BenefitBoxPreconditionEvaluator(Config(), new BenefitBoxClaimPolicy(true, 9), new FixedClock(Now));
        Assert.Equal(PreconditionStatus.Unsatisfied, invalidBudget.Evaluate(args, Projection(Snapshot())).Status);
    }

    [Fact]
    public void Verifier_confirms_only_linked_full_snapshot_with_exactly_one_box_consumed_and_no_reset_rollback()
    {
        var verifier = new BenefitBoxVerifier();
        var action = ActionFor();
        var after = Snapshot(1);
        var confirmed = verifier.Evaluate(Context(action, after, [ObservationFor(action.Id, after)]));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, confirmed.Causality);
        var unlinked = verifier.Evaluate(Context(action, after, [ObservationFor(null, after)]));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unlinked.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, unlinked.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, unlinked.Causality);
        var unchanged = verifier.Evaluate(Context(action, Snapshot(), [ObservationFor(action.Id, Snapshot())]));
        Assert.Equal(EffectObservation.NotObserved, unchanged.ObservedEffects);
        var droppedTwo = Snapshot(0);
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, droppedTwo, [ObservationFor(action.Id, droppedTwo)])).Verdict);
        var rolledBackReset = Snapshot(1, ResetMs - 1);
        Assert.NotEqual(VerificationVerdict.Confirmed, verifier.Evaluate(Context(action, rolledBackReset, [ObservationFor(action.Id, rolledBackReset)])).Verdict);
        var contradiction = ActionFor(3) with { Baseline = action.Baseline };
        Assert.Equal(VerificationVerdict.Indeterminate, verifier.Evaluate(Context(contradiction, after, [ObservationFor(contradiction.Id, after)])).Verdict);
    }
}
