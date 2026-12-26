using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;

using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Core.Decisions;

public interface IDecisionPipeline
{
    ValueTask<DecisionRecord> SubmitAsync(
        ActionProposal proposal,
        PolicyRef policy,
        int deterministicSeed,
        CancellationToken cancellationToken = default);
}

/// <summary>Decision gate plus atomic admission. A committed Dispatched action is the sole dispatch intent; no executor runs inside this transaction.</summary>
public sealed class DecisionPipeline : IDecisionPipeline
{
    private readonly IActionCatalog _catalog;
    private readonly Dictionary<DomainContractRef, IPreconditionEvaluator> _evaluators;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public DecisionPipeline(
        IActionCatalog catalog,
        IEnumerable<IPreconditionEvaluator> preconditionEvaluators,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        var evaluators = new Dictionary<DomainContractRef, IPreconditionEvaluator>();
        foreach (var evaluator in preconditionEvaluators ?? [])
        {
            if (evaluator is null)
            {
                continue;
            }

            if (!evaluators.TryAdd(evaluator.Contract, evaluator))
            {
                throw new ArgumentException($"Duplicate precondition evaluator for '{evaluator.Contract.Id}' v{evaluator.Contract.Version}.", nameof(preconditionEvaluators));
            }
        }

        _evaluators = evaluators;
    }

    public async ValueTask<DecisionRecord> SubmitAsync(
        ActionProposal proposal,
        PolicyRef policy,
        int deterministicSeed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(policy);

        return await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var now = _clock.UtcNow;
            var decisionId = DecisionId.New();
            var reasons = new List<DecisionReason>();
            StateProjection? current = null;
            ActionTypeDefinition? definition = null;

            Gate(proposal, reasons);
            if (reasons.Count == 0)
            {
                if (!_catalog.TryGet(proposal.ActionType, out var found))
                {
                    reasons.Add(new DecisionReason(ActionReasonCodes.UnknownActionType, $"Action type '{proposal.ActionType.Value}' is not registered."));
                }
                else
                {
                    definition = found;
                    if (!found.AllowedInNormalMode)
                    {
                        reasons.Add(new DecisionReason(ActionReasonCodes.ActionNotAllowed, $"Action type '{proposal.ActionType.Value}' is not allowed in normal mode."));
                    }
                    else if (!_catalog.TryValidateParameters(proposal.ActionType, proposal.Parameters, out var parameterError))
                    {
                        reasons.Add(new DecisionReason(ActionReasonCodes.InvalidParameters, parameterError ?? "Parameters do not satisfy the registered action contract."));
                    }
                    else if (!_catalog.TryValidateExpectedEffects(proposal.ActionType, proposal.ExpectedEffects, out var effectError))
                    {
                        reasons.Add(new DecisionReason(ActionReasonCodes.InvalidExpectedEffects, effectError ?? "Expected effects do not satisfy the registered action contract."));
                    }
                }
            }

            if (reasons.Count == 0)
            {
                current = await context.States.GetCurrentAsync(token);
                if (current is null || current.GameState is null)
                {
                    reasons.Add(new DecisionReason(ActionReasonCodes.ProjectionNotInitialized, "No initialized projection is available."));
                }
                else if (current.Consistency != ConsistencyStatus.Consistent)
                {
                    reasons.Add(new DecisionReason(ActionReasonCodes.ProjectionNotConsistent, $"Projection consistency is {current.Consistency}; actions require Consistent."));
                }
                else if (current.Revision != proposal.BasedOnProjectionRevision || current.LastObservationId != proposal.BasedOnObservationId)
                {
                    reasons.Add(new DecisionReason(
                        ActionReasonCodes.StaleBase,
                        $"Proposal is based on revision {proposal.BasedOnProjectionRevision.Value} / observation {proposal.BasedOnObservationId}, but the current projection is revision {current.Revision.Value} / observation {current.LastObservationId}."));
                }
                else
                {
                    var holder = await context.Actions.GetSlotHolderAsync(token);
                    if (holder is not null)
                    {
                        reasons.Add(new DecisionReason(ActionReasonCodes.ActionSlotBusy, $"The single action slot is held by action '{holder.Value}'."));
                    }
                }
            }

            if (reasons.Count > 0 || current is null || definition is null)
            {
                var rejectedDecision = new DecisionRecord(
                    decisionId, proposal, policy, deterministicSeed, DecisionGateOutcome.Rejected, reasons, now, null);
                await context.Decisions.AddAsync(rejectedDecision, token);
                await AppendDecisionAuditAsync(context, rejectedDecision, token);
                return rejectedDecision;
            }

            var actionId = ActionId.New();
            var baseline = new ActionBaseline(
                current.Revision,
                current.RemotePosition,
                current.LastSnapshotId,
                current.LastObservationId,
                current.GameState!);
            var initial = new ActionRecord(
                actionId,
                decisionId,
                proposal.ActionType,
                proposal.Parameters,
                proposal.BasedOnObservationId,
                proposal.BasedOnProjectionRevision,
                proposal.Preconditions.ToArray(),
                proposal.ExpectedEffects,
                baseline,
                ActionStatus.Proposed,
                null,
                now,
                now,
                null,
                null,
                0,
                null,
                [],
                null,
                1);
            var transitions = new List<ActionTransition>();
            var started = ActionStateMachine.Apply(initial, ActionStatus.Validating, now, "AdmissionStarted");
            transitions.Add(started.Transition);
            var record = started.Next;

            var admittedReasons = new List<DecisionReason>
            {
                new(ActionReasonCodes.ProposalAdmitted, "Proposal passed the decision gate."),
            };
            var validationReasons = new List<DecisionReason>();
            foreach (var precondition in proposal.Preconditions)
            {
                if (precondition is null || precondition.Contract is null || precondition.Arguments is null)
                {
                    validationReasons.Add(new DecisionReason(ActionReasonCodes.PreconditionAmbiguous, "Precondition is incomplete."));
                    continue;
                }

                if (!_evaluators.TryGetValue(precondition.Contract, out var evaluator))
                {
                    validationReasons.Add(new DecisionReason(
                        ActionReasonCodes.PreconditionEvaluatorMissing,
                        $"No evaluator is registered for precondition contract '{precondition.Contract.Id}' v{precondition.Contract.Version}."));
                    continue;
                }

                var evaluation = evaluator.Evaluate(precondition.Arguments, current);
                if (evaluation.Status == PreconditionStatus.Satisfied)
                {
                    continue;
                }

                validationReasons.Add(evaluation.Status == PreconditionStatus.Unsatisfied
                    ? new DecisionReason(ActionReasonCodes.PreconditionUnsatisfied, evaluation.Detail ?? evaluation.Code ?? "Precondition was not satisfied.")
                    : new DecisionReason(ActionReasonCodes.PreconditionAmbiguous, evaluation.Detail ?? evaluation.Code ?? "Precondition could not be evaluated."));
            }

            DecisionRecord decision;
            var releaseSlot = false;
            if (validationReasons.Count > 0)
            {
                var failure = validationReasons[0];
                var rejected = ActionStateMachine.Apply(
                    record,
                    ActionStatus.Rejected,
                    now,
                    failure.Code,
                    evidence: ActionAudit.Payload("action.validation-failed", ("codes", ActionAudit.Strings(validationReasons.Select(static reason => reason.Code).ToArray())), ("detail", ActionAudit.S(failure.Message))));
                transitions.Add(rejected.Transition);
                record = rejected.Next;
                releaseSlot = true;
                admittedReasons.AddRange(validationReasons);
                decision = new DecisionRecord(decisionId, proposal, policy, deterministicSeed, DecisionGateOutcome.AcceptedForAction, admittedReasons, now, actionId);
            }
            else
            {
                var deadline = new UtcInstant(now.Value + definition.VerificationTimeout);
                var accepted = ActionStateMachine.Apply(
                    record,
                    ActionStatus.Accepted,
                    now,
                    "AdmissionAccepted",
                    baseline: baseline,
                    verificationDeadline: deadline);
                transitions.Add(accepted.Transition);
                record = accepted.Next;
                var requestHash = ActionRequestHash.Compute(actionId, proposal.ActionType, proposal.Parameters);
                var dispatchIntent = new DispatchIntent(actionId, proposal.ActionType, proposal.Parameters, requestHash, now);
                var dispatched = ActionStateMachine.Apply(
                    record,
                    ActionStatus.Dispatched,
                    now,
                    "DispatchIntentRecorded",
                    dispatchIntent: dispatchIntent);
                transitions.Add(dispatched.Transition);
                record = dispatched.Next;
                decision = new DecisionRecord(decisionId, proposal, policy, deterministicSeed, DecisionGateOutcome.AcceptedForAction, admittedReasons, now, actionId);
            }

            await context.Decisions.AddAsync(decision, token);
            await context.Actions.SaveAsync(
                new ActionSaveRequest(null, record, transitions, null, null, [], AcquireSlot: true, ReleaseSlot: releaseSlot),
                token);
            await AppendDecisionAuditAsync(context, decision, token);
            foreach (var transition in transitions)
            {
                await ActionAudit.AppendTransitionAsync(context, transition, decisionId, token);
            }

            return decision;
        }, cancellationToken);
    }

    private static void Gate(ActionProposal proposal, List<DecisionReason> reasons)
    {
        if (string.IsNullOrWhiteSpace(proposal.ActionType.Value)
            || proposal.Parameters is null
            || proposal.ExpectedEffects is null
            || proposal.ExpectedEffects.Effects is null
            || proposal.Preconditions is null
            || proposal.BasedOnObservationId.Value == Guid.Empty
            || proposal.BasedOnProjectionRevision.Value <= 0)
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.ProposalIncomplete, "Proposal must name an action type, parameters, a nonempty base, preconditions and expected effects."));
        }
    }

    private static ValueTask AppendDecisionAuditAsync(IUnitOfWorkContext context, DecisionRecord decision, CancellationToken cancellationToken)
    {
        var payload = ActionAudit.Payload(
            "audit.decision.recorded",
            ("outcome", ActionAudit.S(decision.Outcome.ToString())),
            ("policyId", ActionAudit.S(decision.Policy.PolicyId)),
            ("policyVersion", ActionAudit.I(decision.Policy.Version)),
            ("seed", ActionAudit.I(decision.DeterministicSeed)),
            ("actionType", ActionAudit.S(decision.Proposal.ActionType.Value ?? string.Empty)),
            ("reasonCodes", ActionAudit.Strings(decision.Reasons.Select(static reason => reason.Code).ToArray())));
        return ActionAudit.AppendAsync(
            context,
            AuditEventTypes.DecisionRecorded,
            "decision-pipeline",
            decision.DecidedAt,
            decision.ActionId,
            decision.Id,
            null,
            payload,
            cancellationToken);
    }
}