using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Simulation;
using Xunit;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Core.Tests;

public sealed class FakeGameVerifierTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
    private static UtcInstant After(TimeSpan delta) => new(Now.Value + delta);
    private readonly FakeGameVerifier _verifier = new();

    [Fact]
    public void Authoritative_success_with_expected_state_confirms()
    {
        var action = BuyAction();
        var current = Projection(balance: 990, items: 4, level: 1);
        var observation = Observation(action.Id, SuccessEvent(action.Id));
        var result = _verifier.Evaluate(Context(action, current, [observation], [], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.Empty(result.UnexpectedPaths);
        Assert.Contains(result.Proofs, proof => proof.Kind == VerificationProofKind.AuthoritativeSuccess);
    }

    [Fact]
    public void Only_expected_state_observed_without_causal_link_is_not_confirmed()
    {
        var action = BuyAction();
        var current = Projection(balance: 990, items: 4, level: 1);
        var stateOnly = Observation(actionId: null, new AbsoluteSet(StateTestKit.Path(FakeWorldNames.AccountBalance), new IntegerValue(990)));
        var result = _verifier.Evaluate(Context(action, current, [stateOnly], [], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.Unproven, result.Causality);
        Assert.DoesNotContain(result.Proofs, proof => proof.Kind == VerificationProofKind.AuthoritativeSuccess);
    }

    [Fact]
    public void Authoritative_success_without_expected_state_yet_returns_need_more_evidence_before_deadline()
    {
        var action = BuyAction();
        var baseline = Projection(balance: 1000, items: 3, level: 1);
        var eventOnly = Observation(action.Id, SuccessEvent(action.Id));
        var result = _verifier.Evaluate(Context(action, baseline, [eventOnly], [], deadlineReached: false));

        Assert.Equal(VerificationVerdict.NeedMoreEvidence, result.Verdict);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        Assert.NotEqual(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
    }

    [Fact]
    public void Deadline_without_evidence_is_indeterminate_and_never_failed()
    {
        var action = BuyAction();
        var baseline = Projection(balance: 1000, items: 3, level: 1);
        var result = _verifier.Evaluate(Context(action, baseline, [], [], deadlineReached: true));

        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.DoesNotContain(result.Proofs, proof => proof.Kind is VerificationProofKind.AuthoritativeRejection or VerificationProofKind.NonExecution);
        Assert.Contains(result.Reasons, reason => reason.Code == ActionReasonCodes.VerificationDeadlineReached);
    }

    [Fact]
    public void Authoritative_rejection_fails_with_rejection_proof()
    {
        var action = BuyAction();
        var baseline = Projection(balance: 1000, items: 3, level: 1);
        var rejection = Observation(action.Id, RejectedEvent(action.Id));
        var result = _verifier.Evaluate(Context(action, baseline, [rejection], [], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Failed, result.Verdict);
        Assert.Contains(result.Proofs, proof => proof.Kind == VerificationProofKind.AuthoritativeRejection);
        Assert.Contains(result.Reasons, reason => reason.Code == "RemoteRejected");
    }

    [Fact]
    public void Unexpected_external_change_blocks_confirmation_even_when_scope_matches()
    {
        var action = BuyAction();
        var current = Projection(balance: 990, items: 4, level: 7);
        var observation = Observation(action.Id, SuccessEvent(action.Id));
        var unexpected = new[] { StateTestKit.Path(FakeWorldNames.PlayerLevel) };
        var result = _verifier.Evaluate(Context(action, current, [observation], unexpected, deadlineReached: false));

        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Contains(result.UnexpectedPaths, path => path.Equals(unexpected[0]));
        Assert.Contains(result.Reasons, reason => reason.Code == ActionReasonCodes.UnexpectedStateChange);
    }

    [Fact]
    public void Wrong_effect_delta_at_deadline_is_indeterminate()
    {
        var action = BuyAction();
        var current = Projection(balance: 1003, items: 4, level: 1);
        var observation = Observation(action.Id, SuccessEvent(action.Id));
        var result = _verifier.Evaluate(Context(action, current, [observation], [], deadlineReached: true));

        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.NotEqual(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
    }

    [Fact]
    public void Gain_experience_confirms_only_player_level_and_declares_its_affected_scope()
    {
        var baseProjection = Projection(balance: 1000, items: 3, level: 1);
        var proposal = FakeActionProposalFactory.CreateGainExperienceProposal(baseProjection, amount: 2);
        var action = ActionFrom(proposal, baseProjection);
        var declared = _verifier.DeclareAffectedPaths(action);
        Assert.Equal([StateTestKit.Path(FakeWorldNames.PlayerLevel)], declared);

        var current = Projection(balance: 1000, items: 3, level: 3);
        var observation = Observation(action.Id, SuccessEvent(action.Id, "GainExperience"));
        var result = _verifier.Evaluate(Context(action, current, [observation], [], deadlineReached: false));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
    }

    [Fact]
    public void Authoritative_promotion_receipt_explains_bonus_items_and_confirms()
    {
        var action = BuyAction();
        var current = Projection(balance: 990, items: 6, level: 1);
        var bonusEvent = new EventUpdate("actionSucceeded", new DomainContractRef("fake.event", 1), EventData(
            action.Id, "BuyItem", success: true, ("promotionId", new TextValue("promo-7")), ("bonusItems", new IntegerValue(2))));
        var observation = Observation(action.Id, bonusEvent);

        var result = _verifier.Evaluate(Context(action, current, [observation], [], deadlineReached: false));

        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(EffectObservation.ExpectedStateObserved, result.ObservedEffects);
        Assert.Equal(CausalityAssessment.ProvenByAuthoritativeLink, result.Causality);
        var deviation = Assert.Single(result.ExplainedDeviations);
        Assert.Equal("promo-7", deviation.Source);
        Assert.Equal(ActionReasonCodes.ExplainedDeviation, deviation.ReasonCode);
        Assert.Contains(result.Reasons, static r => r.Code == ActionReasonCodes.ExplainedDeviation);
    }

    [Fact]
    public void Surplus_items_without_authoritative_explanation_do_not_confirm()
    {
        var action = BuyAction();
        var current = Projection(balance: 990, items: 6, level: 1);
        var observation = Observation(action.Id, SuccessEvent(action.Id));

        var result = _verifier.Evaluate(Context(action, current, [observation], [], deadlineReached: false));

        Assert.NotEqual(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(VerificationVerdict.Indeterminate, result.Verdict);
        Assert.Contains(result.Reasons, static r => r.Code == ActionReasonCodes.UnexplainedDeviation);
        Assert.Empty(result.ExplainedDeviations);
    }

    private static VerificationContext Context(
        ActionRecord action,
        StateProjection current,
        IReadOnlyList<ObservationRecord> observations,
        IReadOnlyList<StatePath> unexpected,
        bool deadlineReached)
    {
        return new VerificationContext(action, action.Baseline, current, observations, unexpected, After(TimeSpan.FromSeconds(1)), deadlineReached);
    }

    private static ActionRecord BuyAction()
    {
        var baseProjection = Projection(balance: 1000, items: 3, level: 1);
        return ActionFrom(FakeActionProposalFactory.CreateBuyItemProposal(baseProjection, 1), baseProjection);
    }

    private static ActionRecord ActionFrom(ActionProposal proposal, StateProjection baseProjection)
    {
        var baseline = new ActionBaseline(baseProjection.Revision, baseProjection.RemotePosition, baseProjection.LastSnapshotId, baseProjection.LastObservationId, baseProjection.GameState!);
        var id = ActionId.New();
        return new ActionRecord(
            id,
            DecisionId.New(),
            proposal.ActionType,
            proposal.Parameters,
            proposal.BasedOnObservationId,
            proposal.BasedOnProjectionRevision,
            proposal.Preconditions,
            proposal.ExpectedEffects,
            baseline,
            ActionStatus.AwaitingObservation,
            null,
            Now,
            Now,
            Now,
            After(TimeSpan.FromSeconds(5)),
            1,
            null,
            [],
            new DispatchIntent(id, proposal.ActionType, proposal.Parameters, "hash", Now),
            4);
    }

    private static StateProjection Projection(long balance, long items, long level)
    {
        return new StateProjection(new ProjectionRevision(2), new RemotePosition(FakeWorldNames.RemoteNamespace, "P:1"), null, ObservationId.New(), ConsistencyStatus.Consistent, StateTestKit.State(balance, items, level), null);
    }

    private static EventUpdate SuccessEvent(ActionId actionId, string operation = "BuyItem")
    {
        return new EventUpdate("actionSucceeded", new DomainContractRef("fake.event", 1), EventData(actionId, operation, success: true));
    }

    private static EventUpdate RejectedEvent(ActionId actionId)
    {
        return new EventUpdate("actionRejected", new DomainContractRef("fake.event", 1), EventData(actionId, "BuyItem", success: false));
    }

    private static DomainObject EventData(ActionId actionId, string operation, bool success, params (string Name, DomainValue Value)[] extraFields)
    {
        var fields = new List<DomainField>
        {
            new("actionId", new TextValue(actionId.ToString())),
            new("operation", new TextValue(operation)),
            new("success", new BoolValue(success)),
        };
        foreach (var (name, value) in extraFields)
        {
            fields.Add(new DomainField(name, value));
        }

        return new DomainObject(new DomainContractRef("fake.event.data", 1), new ObjectValue(fields));
    }

    private static ObservationRecord Observation(ActionId? actionId, params NormalizedUpdate[] updates)
    {
        return new ObservationRecord(
            ObservationId.New(),
            2,
            new SourceId(FakeWorldNames.SourceId),
            null,
            actionId,
            Now,
            "fake.v1",
            new RemotePosition(FakeWorldNames.RemoteNamespace, "P:1"),
            new RawPayload("application/json", []),
            new NormalizerRef("fake.normalizer", 1),
            FakeWorldNames.Schema,
            updates,
            ObservationProcessingStatus.Applied,
            null);
    }
}
