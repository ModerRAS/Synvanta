using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class SignStrategyAndVerifierTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
    private static readonly SignConfig Config = new([7, 14]);
    private static readonly SignClaimSettings Enabled = new(EnableDailySign: true, EnableGradeRewards: true);
    private static readonly FixedOffsetSignBusinessCalendar Calendar = new(TimeSpan.Zero);

    [Fact]
    public async Task Strategy_proposes_one_daily_action_first_even_when_grades_are_due()
    {
        var context = StrategyContextFrom(UnsignedLedger());
        var strategy = new SignStrategy(Config, Enabled, Calendar);

        var proposals = await strategy.ProposeAsync(context, TestContext.Current.CancellationToken);

        var proposal = Assert.Single(proposals);
        Assert.Equal(SignGameContracts.DailySignAction, proposal.ActionType);
        Assert.Equal(context.Projection.LastObservationId, proposal.BasedOnObservationId);
        Assert.Equal(context.Projection.Revision, proposal.BasedOnProjectionRevision);
        Assert.True(SignGameValues.TryReadCommand(proposal.ActionType, proposal.Parameters, out var command, out _));
        Assert.Equal(SignCommand.FreeDailySign(), command);
        Assert.Single(proposal.Preconditions);
        Assert.Equal(SignGameContracts.PreconditionContract, proposal.Preconditions[0].Contract);
        Assert.Equal(SignGameContracts.EffectContract, proposal.ExpectedEffects.Contract);
        Assert.Single(proposal.ExpectedEffects.Effects);
    }

    [Fact]
    public async Task Strategy_proposes_only_one_grade_action_after_daily_is_signed()
    {
        var ledger = new SignLedgerSnapshot(14, 0, new SignLastSignTime.SignedAt(Now.Value.ToUnixTimeMilliseconds()), new HashSet<int> { 0 });
        var strategy = new SignStrategy(Config, Enabled, Calendar);

        var proposals = await strategy.ProposeAsync(StrategyContextFrom(ledger), TestContext.Current.CancellationToken);

        var proposal = Assert.Single(proposals);
        Assert.Equal(SignGameContracts.GradeRewardAction, proposal.ActionType);
        Assert.True(SignGameValues.TryReadCommand(proposal.ActionType, proposal.Parameters, out var command, out _));
        Assert.Equal(SignCommand.GradeReward(1), command);
    }

    [Fact]
    public async Task Strategy_defaults_to_no_proposals_and_unknown_time_also_produces_none()
    {
        var disabled = new SignStrategy(Config, SignClaimSettings.Disabled, Calendar);
        var unknownTimeLedger = new SignLedgerSnapshot(14, 0, null, new HashSet<int>());
        var unknownTime = new SignStrategy(Config, Enabled, Calendar);

        Assert.Empty(await disabled.ProposeAsync(StrategyContextFrom(UnsignedLedger()), TestContext.Current.CancellationToken));
        Assert.Empty(await unknownTime.ProposeAsync(StrategyContextFrom(unknownTimeLedger), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Precondition_rechecks_current_projection_for_the_requested_action()
    {
        var clock = new FixedClock(Now);
        var evaluator = new SignPreconditionEvaluator(Config, Enabled, Calendar, clock);
        var projection = Projection(UnsignedLedger());
        var daily = SignGameValues.CreateArguments(SignCommand.FreeDailySign());
        var grade = SignGameValues.CreateArguments(SignCommand.GradeReward(1));

        Assert.Equal(PreconditionStatus.Satisfied, evaluator.Evaluate(daily, projection).Status);
        Assert.Equal(PreconditionStatus.Satisfied, evaluator.Evaluate(grade, projection).Status);

        var signedProjection = Projection(SignedTodayLedger());
        var rejected = evaluator.Evaluate(daily, signedProjection);
        Assert.Equal(PreconditionStatus.Unsatisfied, rejected.Status);
        Assert.Equal("SignNotEligible", rejected.Code);

        var tooHigh = SignGameValues.CreateArguments(SignCommand.GradeReward(99));
        Assert.Equal(PreconditionStatus.Unsatisfied, evaluator.Evaluate(tooHigh, projection).Status);

        var paid = new DomainObject(SignGameContracts.ArgumentContract, new ObjectValue([new DomainField(SignStateFields.PatchDay, new IntegerValue(1))]));
        Assert.Equal(PreconditionStatus.Unsatisfied, evaluator.Evaluate(paid, projection).Status);

        var inconsistent = projection with { Consistency = ConsistencyStatus.RecalibrationRequired };
        Assert.Equal(PreconditionStatus.Unknown, evaluator.Evaluate(daily, inconsistent).Status);
    }

    [Fact]
    public void Verifier_confirms_daily_only_with_correlated_authoritative_snapshot()
    {
        var baseline = UnsignedLedger();
        var current = SignedTodayLedger();
        var action = ActionRecordFor(SignCommand.FreeDailySign(), baseline);
        var observation = ObservationRecordFor(action.Id, current);
        var verifier = new SignVerifier(Config, Calendar);

        var result = verifier.Evaluate(Context(action, current, [observation], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(result.Proofs).Kind);
        Assert.Contains(observation.Id, result.SupportingObservationIds);
    }

    [Fact]
    public void Verifier_never_confirms_from_uncorrelated_snapshot_or_expected_value_alone()
    {
        var baseline = UnsignedLedger();
        var current = SignedTodayLedger();
        var action = ActionRecordFor(SignCommand.FreeDailySign(), baseline);
        var unrelated = ObservationRecordFor(actionId: null, current);
        var verifier = new SignVerifier(Config, Calendar);

        var waiting = verifier.Evaluate(Context(action, current, [unrelated], deadlineReached: false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, waiting.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, waiting.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, waiting.Causality);
        Assert.Empty(waiting.Proofs);

        var overdue = verifier.Evaluate(Context(action, current, [unrelated], deadlineReached: true));
        Assert.Equal(VerificationVerdict.Indeterminate, overdue.Verdict);
    }

    [Fact]
    public void Verifier_does_not_confirm_a_contradictory_or_unchanged_baseline()
    {
        var signed = SignedTodayLedger();
        var alreadySignedAction = ActionRecordFor(SignCommand.FreeDailySign(), signed);
        var verifier = new SignVerifier(Config, Calendar);

        var contradiction = verifier.Evaluate(Context(
            alreadySignedAction,
            signed,
            [ObservationRecordFor(alreadySignedAction.Id, signed)],
            deadlineReached: false));
        Assert.Equal(VerificationVerdict.Indeterminate, contradiction.Verdict);
        Assert.Equal("SignBaselineContradiction", Assert.Single(contradiction.Reasons).Code);

        var unchanged = UnsignedLedger();
        var unchangedAction = ActionRecordFor(SignCommand.FreeDailySign(), unchanged);
        var waiting = verifier.Evaluate(Context(unchangedAction, unchanged, [], deadlineReached: false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, waiting.Verdict);
        Assert.Equal(EffectObservation.NotObserved, waiting.ObservedEffects);
        Assert.Equal(CausalityAssessment.NotAssessed, waiting.Causality);
    }

    [Fact]
    public void Verifier_confirms_grade_reward_only_when_recorded_transition_is_correlated()
    {
        var baseline = new SignLedgerSnapshot(14, 0, new SignLastSignTime.SignedAt(0), new HashSet<int>());
        var current = new SignLedgerSnapshot(14, 0, new SignLastSignTime.SignedAt(0), new HashSet<int> { 0 });
        var action = ActionRecordFor(SignCommand.GradeReward(0), baseline);
        var observation = ObservationRecordFor(action.Id, current);
        var verifier = new SignVerifier(Config, Calendar);

        var confirmed = verifier.Evaluate(Context(action, current, [observation], deadlineReached: false));
        Assert.Equal(VerificationVerdict.Confirmed, confirmed.Verdict);

        var unlinked = verifier.Evaluate(Context(action, current, [ObservationRecordFor(null, current)], deadlineReached: false));
        Assert.Equal(VerificationVerdict.NeedMoreEvidence, unlinked.Verdict);
    }

    [Fact]
    public void Verifier_refuses_grade_transition_when_baseline_grade_record_is_unknown()
    {
        var baseline = new SignLedgerSnapshot(14, 0, new SignLastSignTime.SignedAt(0), null);
        var current = new SignLedgerSnapshot(14, 0, new SignLastSignTime.SignedAt(0), new HashSet<int> { 0 });
        var action = ActionRecordFor(SignCommand.GradeReward(0), baseline);
        var verifier = new SignVerifier(Config, Calendar);

        var result = verifier.Evaluate(Context(action, current, [ObservationRecordFor(action.Id, current)], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.Equal("SignBaselineContradiction", Assert.Single(result.Reasons).Code);
    }

    private static SignLedgerSnapshot UnsignedLedger() =>
        new(14, 0, new SignLastSignTime.SignedAt(0), new HashSet<int>());

    private static SignLedgerSnapshot SignedTodayLedger() =>
        new(15, 0, new SignLastSignTime.SignedAt(Now.Value.ToUnixTimeMilliseconds()), new HashSet<int>());

    private static StateProjection Projection(SignLedgerSnapshot ledger)
    {
        var observationId = ObservationId.New();
        return new StateProjection(
            new ProjectionRevision(1),
            new RemotePosition("mygarden.sync", "p1"),
            null,
            observationId,
            ConsistencyStatus.Consistent,
            SignGameStateMapper.ToGameState(ledger),
            null);
    }

    private static StrategyContext StrategyContextFrom(SignLedgerSnapshot ledger) =>
        new(Projection(ledger), Now, DeterministicSeed: 0);

    private static ActionRecord ActionRecordFor(SignCommand command, SignLedgerSnapshot baselineLedger)
    {
        var arguments = SignGameValues.CreateArguments(command);
        return new ActionRecord(
            ActionId.New(),
            DecisionId.New(),
            SignGameValues.ActionTypeOf(command),
            arguments,
            ObservationId.New(),
            new ProjectionRevision(1),
            [new Precondition(SignGameContracts.PreconditionContract, arguments)],
            SignGameValues.CreateExpectedEffects(command),
            new ActionBaseline(new ProjectionRevision(1), null, null, null, SignGameStateMapper.ToGameState(baselineLedger)),
            ActionStatus.AwaitingObservation,
            null,
            Now,
            Now,
            Now,
            new UtcInstant(Now.Value.AddSeconds(60)),
            1,
            null,
            [],
            null,
            1);
    }

    private static ObservationRecord ObservationRecordFor(ActionId? actionId, SignLedgerSnapshot state) =>
        new(
            ObservationId.New(),
            1,
            SignGameContracts.Source,
            null,
            actionId,
            Now,
            SignGameContracts.ProtocolVersion,
            new RemotePosition("mygarden.sync", "p2"),
            new RawPayload(SignGameContracts.PayloadContentType, []),
            SignGameContracts.Normalizer,
            SignGameContracts.StateSchema,
            [new FullSnapshot(SignGameStateMapper.ToGameState(state))],
            ObservationProcessingStatus.Applied,
            null);

    private static VerificationContext Context(ActionRecord action, SignLedgerSnapshot current, IReadOnlyList<ObservationRecord> observations, bool deadlineReached) =>
        new(
            action,
            action.Baseline,
            Projection(current),
            observations,
            [],
            Now,
            deadlineReached);

    private sealed class FixedClock(UtcInstant now) : IClock
    {
        public UtcInstant UtcNow { get; } = now;

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
