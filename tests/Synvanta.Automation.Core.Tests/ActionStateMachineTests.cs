using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;
using Xunit;

namespace Synvanta.Automation.Core.Tests;

public sealed class ActionStateMachineTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
    private static UtcInstant After(TimeSpan delta) => new(Now.Value + delta);

    private static readonly (ActionStatus From, ActionStatus To)[] LegalEdges =
    [
        (ActionStatus.Proposed, ActionStatus.Validating),
        (ActionStatus.Proposed, ActionStatus.Cancelled),
        (ActionStatus.Validating, ActionStatus.Accepted),
        (ActionStatus.Validating, ActionStatus.Rejected),
        (ActionStatus.Validating, ActionStatus.Cancelled),
        (ActionStatus.Accepted, ActionStatus.Dispatched),
        (ActionStatus.Accepted, ActionStatus.Cancelled),
        (ActionStatus.Dispatched, ActionStatus.AwaitingObservation),
        (ActionStatus.Dispatched, ActionStatus.Indeterminate),
        (ActionStatus.Dispatched, ActionStatus.Failed),
        (ActionStatus.AwaitingObservation, ActionStatus.Verifying),
        (ActionStatus.AwaitingObservation, ActionStatus.Indeterminate),
        (ActionStatus.Verifying, ActionStatus.Confirmed),
        (ActionStatus.Verifying, ActionStatus.Failed),
        (ActionStatus.Verifying, ActionStatus.AwaitingObservation),
        (ActionStatus.Verifying, ActionStatus.Indeterminate),
        (ActionStatus.Verifying, ActionStatus.Cancelled),
        (ActionStatus.Indeterminate, ActionStatus.Verifying),
    ];

    [Fact]
    public void Transition_table_is_exactly_the_eighteen_published_edges()
    {
        Assert.Equal(18, LegalEdges.Length);
        Assert.Equal(18, LegalEdges.Distinct().Count());
        var actual = new List<(ActionStatus From, ActionStatus To)>();
        foreach (var from in Enum.GetValues<ActionStatus>())
        {
            Assert.Equal(from is ActionStatus.Confirmed or ActionStatus.Rejected or ActionStatus.Failed or ActionStatus.Cancelled, ActionStateMachine.IsTerminal(from));
            foreach (var to in Enum.GetValues<ActionStatus>())
            {
                if (ActionStateMachine.IsLegalTransition(from, to))
                {
                    actual.Add((from, to));
                }
            }
        }

        Assert.Equal(LegalEdges.OrderBy(edge => edge.From).ThenBy(edge => edge.To), actual.OrderBy(edge => edge.From).ThenBy(edge => edge.To));
    }

    [Fact]
    public void Every_legal_edge_applies_with_correct_state_history_and_no_illegal_edge_does()
    {
        var legal = LegalEdges.ToHashSet();
        foreach (var from in Enum.GetValues<ActionStatus>())
        {
            foreach (var to in Enum.GetValues<ActionStatus>())
            {
                var source = Source(from);
                var act = () => ActionStateMachine.Apply(
                    source,
                    to,
                    After(TimeSpan.FromSeconds(1)),
                    "test.transition",
                    baseline: source.Baseline,
                    verificationDeadline: After(TimeSpan.FromMinutes(1)),
                    dispatchIntent: new DispatchIntent(source.Id, source.ActionType, source.Parameters, "hash", Now),
                    verificationId: VerificationId.New(),
                    addEvidence: [ObservationId.New()]);

                if (!legal.Contains((from, to)))
                {
                    Assert.Throws<InvalidActionTransitionException>(() => act());
                    continue;
                }

                var result = act();
                Assert.Equal(to, result.Next.Status);
                Assert.Equal(from, result.Transition.From);
                Assert.Equal(to, result.Transition.To);
                Assert.Equal(source.RowVersion, result.Transition.Sequence);
                Assert.Equal(source.RowVersion + 1, result.Next.RowVersion);
                Assert.Equal(source.Id, result.Transition.ActionId);
                Assert.Equal(ActionStateMachine.IsTerminal(to), result.Next.FinalStatus == to);
                if (!ActionStateMachine.IsTerminal(to))
                {
                    Assert.Null(result.Next.FinalStatus);
                }

                Assert.InRange(result.Next.DispatchAttemptCount, 0, 1);
                if (to == ActionStatus.Dispatched)
                {
                    Assert.Equal(1, result.Next.DispatchAttemptCount);
                    Assert.NotNull(result.Next.DispatchIntent);
                }

            }
        }
    }

    [Fact]
    public void Terminal_states_have_no_outgoing_edges()
    {
        foreach (var terminal in new[] { ActionStatus.Confirmed, ActionStatus.Rejected, ActionStatus.Failed, ActionStatus.Cancelled })
        {
            Assert.True(ActionStateMachine.IsTerminal(terminal));
            foreach (var to in Enum.GetValues<ActionStatus>())
            {
                Assert.False(ActionStateMachine.IsLegalTransition(terminal, to));
            }
        }

        Assert.False(ActionStateMachine.IsTerminal(ActionStatus.Indeterminate));
    }

    [Fact]
    public void Indeterminate_keeps_slot_and_can_only_reenter_verification()
    {
        var source = Source(ActionStatus.Indeterminate);
        foreach (var to in Enum.GetValues<ActionStatus>().Where(status => status != ActionStatus.Verifying))
        {
            Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(source, to, Now, "illegal"));
        }

        var result = ActionStateMachine.Apply(source, ActionStatus.Verifying, Now, "retry.verify");
        Assert.Null(result.Next.FinalStatus);
        Assert.Equal(1, result.Next.DispatchAttemptCount);
    }

    [Fact]
    public void Accepted_requires_a_future_deadline_and_baseline()
    {
        var source = Source(ActionStatus.Validating);
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(source, ActionStatus.Accepted, Now, "accept"));
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(source, ActionStatus.Accepted, Now, "accept", baseline: source.Baseline, verificationDeadline: Now));
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(source, ActionStatus.Accepted, Now, "accept", baseline: source.Baseline, verificationDeadline: After(TimeSpan.FromMilliseconds(-1))));
    }

    [Fact]
    public void Dispatched_accepts_at_most_one_attempt_and_requires_intent()
    {
        var accepted = Source(ActionStatus.Accepted);
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(accepted, ActionStatus.Dispatched, Now, "dispatch"));
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(accepted, ActionStatus.Dispatched, Now, "dispatch", dispatchIntent: new DispatchIntent(ActionId.New(), accepted.ActionType, accepted.Parameters, "hash", Now)));
        var alreadyDispatched = Source(ActionStatus.Accepted, dispatchAttempts: 1);
        var intent = new DispatchIntent(alreadyDispatched.Id, alreadyDispatched.ActionType, alreadyDispatched.Parameters, "hash", Now);
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(alreadyDispatched, ActionStatus.Dispatched, Now, "dispatch", dispatchIntent: intent));
    }

    [Fact]
    public void Verification_results_from_verifying_require_a_verification_id()
    {
        var verifying = Source(ActionStatus.Verifying);
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(verifying, ActionStatus.Confirmed, Now, "confirm"));
        Assert.Throws<InvalidActionTransitionException>(() => ActionStateMachine.Apply(verifying, ActionStatus.Failed, Now, "fail"));
        var result = ActionStateMachine.Apply(verifying, ActionStatus.Confirmed, Now, "confirm", verificationId: VerificationId.New());
        Assert.Equal(ActionStatus.Confirmed, result.Next.FinalStatus);
    }

    private static ActionRecord Source(ActionStatus status, int? dispatchAttempts = null)
    {
        var id = ActionId.New();
        var observationId = ObservationId.New();
        var type = new ActionType("TestAction");
        var parameters = new DomainObject(new DomainContractRef("test.action", 1), new ObjectValue([new DomainField("quantity", new IntegerValue(1))]));
        var baseline = new ActionBaseline(new ProjectionRevision(1), new RemotePosition("fake-world", "P:0"), null, observationId, StateTestKit.State());
        var postDispatch = status is ActionStatus.Dispatched or ActionStatus.AwaitingObservation or ActionStatus.Verifying or ActionStatus.Indeterminate or ActionStatus.Confirmed or ActionStatus.Failed;
        var attempts = dispatchAttempts ?? (postDispatch ? 1 : 0);
        var intent = postDispatch ? new DispatchIntent(id, type, parameters, "hash", Now) : null;
        var expected = new ExpectedEffects(new DomainContractRef("test.effects", 1), [new ExpectedEffect("TestAction", parameters)]);
        return new ActionRecord(
            id,
            DecisionId.New(),
            type,
            parameters,
            observationId,
            new ProjectionRevision(1),
            [],
            expected,
            baseline,
            status,
            ActionStateMachine.IsTerminal(status) ? status : null,
            Now,
            Now,
            postDispatch ? Now : null,
            postDispatch || status is ActionStatus.Accepted or ActionStatus.Validating ? After(TimeSpan.FromSeconds(5)) : null,
            attempts,
            null,
            [],
            intent,
            4);
    }
}