using FsCheck;
using FsCheck.Xunit;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;
using Xunit;

namespace Synvanta.Automation.Core.Tests;

public sealed class ActionStateMachineProperties
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
    private static UtcInstant At(TimeSpan delta) => new(Now.Value + delta);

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

    [Property(MaxTest = 300, QuietOnSuccess = true)]
    public bool Only_published_edges_apply_and_every_result_preserves_lifecycle_invariants(int fromValue, int toValue)
    {
        var statuses = Enum.GetValues<ActionStatus>();
        var from = statuses[Math.Abs(fromValue) % statuses.Length];
        var to = statuses[Math.Abs(toValue) % statuses.Length];
        var source = Source(from);
        var allowed = LegalEdges.Contains((from, to));
        ActionTransitionResult result;
        try
        {
            result = ActionStateMachine.Apply(
                source,
                to,
                At(TimeSpan.FromMilliseconds(1)),
                "property-transition",
                baseline: new ActionBaseline(new ProjectionRevision(1), null, null, source.BasedOnObservationId, StateTestKit.State()),
                verificationDeadline: At(TimeSpan.FromSeconds(5)),
                dispatchIntent: new DispatchIntent(source.Id, source.ActionType, source.Parameters, "sha256", Now),
                verificationId: VerificationId.New());
        }
        catch (InvalidActionTransitionException)
        {
            return !allowed;
        }

        return allowed
            && result.Next.Status == to
            && result.Next.RowVersion == source.RowVersion + 1
            && result.Transition.Sequence == source.RowVersion
            && result.Transition.From == from
            && result.Transition.To == to
            && result.Next.DispatchAttemptCount <= 1
            && (to == ActionStatus.Confirmed || to == ActionStatus.Failed || to == ActionStatus.Rejected || to == ActionStatus.Cancelled
                ? result.Next.FinalStatus == to
                : result.Next.FinalStatus is null);
    }

    [Property(MaxTest = 200, QuietOnSuccess = true)]
    public bool Terminal_states_never_accept_any_transition(int terminalValue, int toValue)
    {
        var terminals = new[] { ActionStatus.Confirmed, ActionStatus.Failed, ActionStatus.Rejected, ActionStatus.Cancelled };
        var statuses = Enum.GetValues<ActionStatus>();
        var from = terminals[Math.Abs(terminalValue) % terminals.Length];
        var to = statuses[Math.Abs(toValue) % statuses.Length];
        var source = Source(from);
        Assert.Throws<InvalidActionTransitionException>(() =>
            ActionStateMachine.Apply(source, to, At(TimeSpan.FromSeconds(1)), "after-terminal", verificationId: VerificationId.New(), dispatchIntent: new DispatchIntent(source.Id, source.ActionType, source.Parameters, "sha256", Now), baseline: source.Baseline, verificationDeadline: At(TimeSpan.FromSeconds(30))));
        return true;
    }

    private static ActionRecord Source(ActionStatus status)
    {
        var id = ActionId.New();
        var observationId = ObservationId.New();
        var type = new ActionType("TestAction");
        var parameters = new DomainObject(new DomainContractRef("test.action", 1), new ObjectValue([new DomainField("quantity", new IntegerValue(1))]));
        var baseline = new ActionBaseline(new ProjectionRevision(1), new RemotePosition("fake-world", "P:0"), null, observationId, StateTestKit.State());
        var postDispatch = status is ActionStatus.Dispatched or ActionStatus.AwaitingObservation or ActionStatus.Verifying or ActionStatus.Indeterminate or ActionStatus.Confirmed or ActionStatus.Failed;
        var attempts = postDispatch ? 1 : 0;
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
            postDispatch || status is ActionStatus.Accepted or ActionStatus.Validating ? At(TimeSpan.FromSeconds(5)) : null,
            attempts,
            null,
            [],
            intent,
            4);
    }
}