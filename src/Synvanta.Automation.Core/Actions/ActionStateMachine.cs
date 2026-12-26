using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Core.Actions;

public sealed record ActionTransitionResult(ActionRecord Next, ActionTransition Transition);

public sealed class InvalidActionTransitionException : Exception
{
    public InvalidActionTransitionException(string message) : base(message)
    {
    }
}

/// <summary>Pure 11-state action state machine. Every status change must pass through Apply; only T1-T18 exist.</summary>
public static class ActionStateMachine
{
    public static bool IsTerminal(ActionStatus status) => status is ActionStatus.Confirmed or ActionStatus.Failed or ActionStatus.Rejected or ActionStatus.Cancelled;

    public static bool IsLegalTransition(ActionStatus from, ActionStatus to) => (from, to) switch
    {
        (ActionStatus.Proposed, ActionStatus.Validating) => true,
        (ActionStatus.Proposed, ActionStatus.Cancelled) => true,
        (ActionStatus.Validating, ActionStatus.Accepted) => true,
        (ActionStatus.Validating, ActionStatus.Rejected) => true,
        (ActionStatus.Validating, ActionStatus.Cancelled) => true,
        (ActionStatus.Accepted, ActionStatus.Dispatched) => true,
        (ActionStatus.Accepted, ActionStatus.Cancelled) => true,
        (ActionStatus.Dispatched, ActionStatus.AwaitingObservation) => true,
        (ActionStatus.Dispatched, ActionStatus.Indeterminate) => true,
        (ActionStatus.Dispatched, ActionStatus.Failed) => true,
        (ActionStatus.AwaitingObservation, ActionStatus.Verifying) => true,
        (ActionStatus.AwaitingObservation, ActionStatus.Indeterminate) => true,
        (ActionStatus.Verifying, ActionStatus.Confirmed) => true,
        (ActionStatus.Verifying, ActionStatus.Failed) => true,
        (ActionStatus.Verifying, ActionStatus.AwaitingObservation) => true,
        (ActionStatus.Verifying, ActionStatus.Indeterminate) => true,
        (ActionStatus.Verifying, ActionStatus.Cancelled) => true,
        (ActionStatus.Indeterminate, ActionStatus.Verifying) => true,
        _ => false,
    };

    public static ActionTransitionResult Apply(
        ActionRecord action,
        ActionStatus to,
        UtcInstant occurredAt,
        string reasonCode,
        DomainObject? evidence = null,
        ActionBaseline? baseline = null,
        UtcInstant? verificationDeadline = null,
        DispatchIntent? dispatchIntent = null,
        VerificationId? verificationId = null,
        IReadOnlyList<ObservationId>? addEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            throw new ArgumentException("A transition reason code is required.", nameof(reasonCode));
        }

        var from = action.Status;
        if (!IsLegalTransition(from, to))
        {
            throw new InvalidActionTransitionException($"Transition {from} -> {to} is not permitted for action '{action.Id}'.");
        }

        if (IsTerminal(from))
        {
            throw new InvalidActionTransitionException($"Action '{action.Id}' is terminal ({from}) and cannot transition to {to}.");
        }

        var next = action with { Status = to, FinalStatus = IsTerminal(to) ? to : null, UpdatedAt = occurredAt, RowVersion = action.RowVersion + 1 };

        if (to == ActionStatus.Accepted)
        {
            var appliedBaseline = baseline ?? action.Baseline;
            if (appliedBaseline is null)
            {
                throw new InvalidActionTransitionException("Entering Accepted requires a captured baseline.");
            }

            if (verificationDeadline is null)
            {
                throw new InvalidActionTransitionException("Entering Accepted requires a verification deadline.");
            }

            if (verificationDeadline.Value.Value <= occurredAt.Value)
            {
                throw new InvalidActionTransitionException("The verification deadline must be later than the acceptance time.");
            }

            next = next with { Baseline = appliedBaseline, VerificationDeadline = verificationDeadline };
        }

        if (to == ActionStatus.Dispatched)
        {
            if (dispatchIntent is null || string.IsNullOrWhiteSpace(dispatchIntent.RequestSha256))
            {
                throw new InvalidActionTransitionException("Entering Dispatched requires a durable dispatch intent and request hash.");
            }

            if (action.DispatchAttemptCount != 0)
            {
                throw new InvalidActionTransitionException("An action may be dispatched at most once.");
            }

            if (dispatchIntent.ActionId != action.Id)
            {
                throw new InvalidActionTransitionException("The dispatch intent must refer to the same action.");
            }

            next = next with
            {
                DispatchAttemptCount = 1,
                DispatchTime = occurredAt,
                DispatchIntent = dispatchIntent,
            };
        }

        if (to is ActionStatus.Confirmed or ActionStatus.Failed && from == ActionStatus.Verifying && verificationId is null)
        {
            throw new InvalidActionTransitionException("A verification-backed result requires a verification record id.");
        }

        if (verificationId is not null)
        {
            next = next with { LatestVerificationId = verificationId };
        }

        if (addEvidence is { Count: > 0 })
        {
            var merged = new List<ObservationId>(next.VerificationObservationIds);
            foreach (var id in addEvidence)
            {
                if (!merged.Contains(id))
                {
                    merged.Add(id);
                }
            }

            next = next with { VerificationObservationIds = merged };
        }

        var transitionEvidence = evidence ?? ActionAudit.Payload("action.transition", ("reason", ActionAudit.S(reasonCode)));
        var transition = new ActionTransition(action.Id, action.RowVersion, from, to, occurredAt, reasonCode, transitionEvidence);
        return new ActionTransitionResult(next, transition);
    }
}

