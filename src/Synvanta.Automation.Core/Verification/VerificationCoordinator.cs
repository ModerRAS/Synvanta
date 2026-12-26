using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Core.Actions;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Core.Verification;

public interface IVerificationCoordinator : IObservationCommittedHandler
{
    ValueTask<int> ProcessDueDeadlinesAsync(CancellationToken cancellationToken = default);

    /// <summary>R5-only explicit verification; allowed while the runtime gate is still closed during recovery.</summary>
    ValueTask<ActionRecord?> VerifyForRecoveryAsync(ObservationId observationId, CancellationToken cancellationToken = default);
}

/// <summary>Pure-verifier orchestration: gathers persisted evidence, enforces hard guards, and commits transitions atomically.</summary>
public sealed class VerificationCoordinator : IVerificationCoordinator
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IActionVerifier _verifier;
    private readonly IClock _clock;
    private readonly IRuntimeGate? _gate;

    public VerificationCoordinator(IUnitOfWork unitOfWork, IActionVerifier verifier, IClock clock, IRuntimeGate? gate = null)
    {
        _unitOfWork = unitOfWork;
        _verifier = verifier;
        _clock = clock;
        _gate = gate;
    }

    public async ValueTask<ActionRecord?> VerifyForRecoveryAsync(ObservationId observationId, CancellationToken cancellationToken = default)
    {
        var candidate = await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var holderId = await context.Actions.GetSlotHolderAsync(token);
            if (holderId is null)
            {
                return ((ActionRecord?)null, (StateProjection?)null);
            }

            var action = await context.Actions.GetAsync(holderId.Value, token);
            var projection = await context.States.GetCurrentAsync(token);
            return ((ActionRecord?)action, (StateProjection?)projection);
        }, cancellationToken);
        if (candidate.Item1 is null || candidate.Item2 is null)
        {
            return null;
        }

        if (candidate.Item1.Status is not (ActionStatus.AwaitingObservation or ActionStatus.Indeterminate or ActionStatus.Dispatched))
        {
            return null;
        }

        return await VerifyAsync(candidate.Item1.Id, observationId, cancellationToken);
    }

    public async ValueTask OnObservationCommittedAsync(IngestResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_gate is not null && !_gate.IsReady)
        {
            return;
        }
        var candidate = await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var holderId = await context.Actions.GetSlotHolderAsync(token);
            if (holderId is null)
            {
                return null;
            }

            var action = await context.Actions.GetAsync(holderId.Value, token);
            var projection = await context.States.GetCurrentAsync(token);
            if (action is null || projection is null)
            {
                return null;
            }

            if (action.Status is not (ActionStatus.AwaitingObservation or ActionStatus.Indeterminate))
            {
                return null;
            }

            if (!_verifier.IsRelevant(action, result.Observation, projection))
            {
                return null;
            }

            return (ActionId?)action.Id;
        }, cancellationToken);

        if (candidate is not null)
        {
            await VerifyAsync(candidate.Value, result.Observation.Id, cancellationToken);
        }
    }

    public async ValueTask<int> ProcessDueDeadlinesAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var candidateIds = await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var nonTerminal = await context.Actions.ListNonTerminalAsync(token);
            return nonTerminal
                .Where(action => action.Status == ActionStatus.AwaitingObservation
                    && action.VerificationDeadline is not null
                    && action.VerificationDeadline.Value.Value <= now.Value)
                .Select(static action => action.Id)
                .ToArray();
        }, cancellationToken);

        var processed = 0;
        foreach (var actionId in candidateIds)
        {
            var next = await VerifyAsync(actionId, null, cancellationToken);
            if (next is not null)
            {
                processed++;
            }
        }

        return processed;
    }

    private async ValueTask<ActionRecord?> VerifyAsync(ActionId actionId, ObservationId? newObservationId, CancellationToken cancellationToken)
    {
        return await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var action = await context.Actions.GetAsync(actionId, token)
                ?? throw new InvalidOperationException($"Action '{actionId}' does not exist.");
            if (action.Status is not (ActionStatus.AwaitingObservation or ActionStatus.Indeterminate))
            {
                return null;
            }

            var current = await context.States.GetCurrentAsync(token)
                ?? throw new InvalidOperationException("Cannot verify an action without a current projection.");
            var now = _clock.UtcNow;
            if (action.VerificationDeadline is null)
            {
                return null;
            }

            var deadlineReached = now.Value >= action.VerificationDeadline.Value.Value;
            var evidenceIds = action.VerificationObservationIds.ToList();
            if (newObservationId is ObservationId newId && !evidenceIds.Contains(newId))
            {
                var newObservation = await context.Observations.GetAsync(newId, token)
                    ?? throw new InvalidOperationException($"Observation '{newId}' does not exist.");
                if (!_verifier.IsRelevant(action, newObservation, current))
                {
                    return null;
                }

                evidenceIds.Add(newId);
            }

            var evidence = new List<ObservationRecord>(evidenceIds.Count);
            foreach (var evidenceId in evidenceIds)
            {
                var observation = await context.Observations.GetAsync(evidenceId, token);
                if (observation is not null)
                {
                    evidence.Add(observation);
                }
            }

            var affectedPaths = _verifier.DeclareAffectedPaths(action);
            var changedPaths = ComputeChangedPaths(action.Baseline.GameState, current.GameState);
            var unexpected = changedPaths.Where(path => !affectedPaths.Contains(path)).ToList();
            var verificationContext = new VerificationContext(
                action, action.Baseline, current, evidence, unexpected, now, deadlineReached);

            VerificationResult evaluated;
            try
            {
                evaluated = _verifier.Evaluate(verificationContext);
            }
            catch (Exception exception)
            {
                evaluated = new VerificationResult(
                    VerificationVerdict.Indeterminate,
                    EffectObservation.Unknown,
                    CausalityAssessment.NotAssessed,
                    [new DecisionReason(ActionReasonCodes.VerifierException, exception.GetType().Name + ": " + exception.Message)],
                    [],
                    [],
                    []);
            }

            var reasons = evaluated.Reasons.ToList();
            var target = evaluated.Verdict;
            var effectiveVerdict = evaluated.Verdict;
            var allUnexpected = new List<StatePath>(evaluated.UnexpectedPaths);
            foreach (var path in unexpected)
            {
                if (!allUnexpected.Contains(path))
                {
                    allUnexpected.Add(path);
                }
            }

            if (target == VerificationVerdict.Confirmed)
            {
                var effectsOk = evaluated.ObservedEffects == EffectObservation.ExpectedStateObserved;
                var causalityOk = evaluated.Causality is CausalityAssessment.ProvenByAuthoritativeLink or CausalityAssessment.ProvenByExplicitExclusion;
                var projectionOk = current.Consistency == ConsistencyStatus.Consistent && current.GameState is not null;
                var deviationsOk = evaluated.ExplainedDeviations.Count == 0
                    || (evaluated.Causality == CausalityAssessment.ProvenByAuthoritativeLink
                        && evaluated.Proofs.Any(proof => proof.Kind == VerificationProofKind.AuthoritativeSuccess));
                if (!effectsOk || !causalityOk || !deviationsOk || allUnexpected.Count > 0 || !projectionOk)
                {
                    target = VerificationVerdict.Indeterminate;
                    effectiveVerdict = VerificationVerdict.Indeterminate;
                    reasons.Add(new DecisionReason(
                        ActionReasonCodes.VerificationContractViolation,
                        "Confirmed requires expected state, proven causality, a consistent projection, no unexpected changes and authoritative explanations for any deviation."));
                    if (allUnexpected.Count > 0)
                    {
                        reasons.Add(new DecisionReason(ActionReasonCodes.UnexpectedStateChange, "State changed outside the verifier's declared affected paths."));
                    }
                }
            }
            else if (target == VerificationVerdict.Failed)
            {
                var proofOk = evaluated.Proofs.Any(proof => proof.Kind is VerificationProofKind.AuthoritativeRejection or VerificationProofKind.NonExecution);
                if (!proofOk)
                {
                    target = VerificationVerdict.Indeterminate;
                    effectiveVerdict = VerificationVerdict.Indeterminate;
                    reasons.Add(new DecisionReason(
                        ActionReasonCodes.VerificationContractViolation,
                        "Failed requires an authoritative rejection or non-execution proof."));
                }
            }
            else if (target == VerificationVerdict.NeedMoreEvidence && deadlineReached)
            {
                target = VerificationVerdict.Indeterminate;
                effectiveVerdict = VerificationVerdict.Indeterminate;
                reasons.Add(new DecisionReason(ActionReasonCodes.VerificationDeadlineReached, "The verification deadline elapsed without enough evidence."));
            }

            if (deadlineReached && target == VerificationVerdict.Indeterminate && evaluated.Verdict == VerificationVerdict.NeedMoreEvidence
                && !reasons.Any(reason => reason.Code == ActionReasonCodes.VerificationDeadlineReached))
            {
                reasons.Add(new DecisionReason(ActionReasonCodes.VerificationDeadlineReached, "The verification deadline elapsed without enough evidence."));
            }

            var effectiveResult = evaluated with
            {
                Verdict = effectiveVerdict,
                Reasons = reasons,
                UnexpectedPaths = allUnexpected,
            };

            var verificationId = VerificationId.New();
            var transitions = new List<ActionTransition>(2);
            var verifying = ActionStateMachine.Apply(
                action,
                ActionStatus.Verifying,
                now,
                "VerificationStarted",
                evidence: ActionAudit.Payload("action.verification-started", ("verificationId", ActionAudit.S(verificationId.ToString()))),
                verificationId: verificationId,
                addEvidence: evidenceIds);
            transitions.Add(verifying.Transition);
            var verifyingRecord = verifying.Next;

            ActionTransitionResult finalStep;
            var releaseSlot = false;
            switch (target)
            {
                case VerificationVerdict.Confirmed:
                    finalStep = ActionStateMachine.Apply(verifyingRecord, ActionStatus.Confirmed, now, ActionReasonCodes.VerificationConfirmed, verificationId: verificationId);
                    releaseSlot = true;
                    break;
                case VerificationVerdict.Failed:
                    finalStep = ActionStateMachine.Apply(verifyingRecord, ActionStatus.Failed, now, ActionReasonCodes.VerificationFailed, verificationId: verificationId);
                    releaseSlot = true;
                    break;
                case VerificationVerdict.NeedMoreEvidence:
                    finalStep = ActionStateMachine.Apply(verifyingRecord, ActionStatus.AwaitingObservation, now, ActionReasonCodes.VerificationNeedsMoreEvidence);
                    break;
                default:
                    var indeterminateReason = deadlineReached && evaluated.Verdict == VerificationVerdict.NeedMoreEvidence
                        ? ActionReasonCodes.VerificationDeadlineReached
                        : ActionReasonCodes.VerificationIndeterminate;
                    finalStep = ActionStateMachine.Apply(verifyingRecord, ActionStatus.Indeterminate, now, indeterminateReason);
                    break;
            }

            transitions.Add(finalStep.Transition);
            var nextAction = finalStep.Next;
            var verificationRecord = new VerificationRecord(verificationId, action.Id, _verifier.Policy, effectiveResult, now);
            var saveRequest = new ActionSaveRequest(
                action,
                nextAction,
                transitions,
                verificationRecord,
                null,
                [],
                false,
                releaseSlot);
            await context.Actions.SaveAsync(saveRequest, token);
            foreach (var transition in transitions)
            {
                await ActionAudit.AppendTransitionAsync(context, transition, action.DecisionId, token);
            }

            var verificationPayload = ActionAudit.Payload(
                "audit.verification.recorded",
                ("verificationId", ActionAudit.S(verificationId.ToString())),
                ("verdict", ActionAudit.S(effectiveResult.Verdict.ToString())),
                ("observedEffects", ActionAudit.S(effectiveResult.ObservedEffects.ToString())),
                ("causality", ActionAudit.S(effectiveResult.Causality.ToString())),
                ("reasonCodes", ActionAudit.Strings(reasons.Select(static reason => reason.Code).Distinct().ToArray())),
                ("unexpectedPaths", ActionAudit.Strings(allUnexpected.Select(static path => path.ToString()).ToArray())),
                ("deadlineReached", ActionAudit.B(deadlineReached)));
            await ActionAudit.AppendAsync(
                context,
                AuditEventTypes.VerificationRecorded,
                "verification-coordinator",
                now,
                action.Id,
                action.DecisionId,
                null,
                verificationPayload,
                token);
            return nextAction;
        }, cancellationToken);
    }

    internal static List<StatePath> ComputeChangedPaths(GameState baseline, GameState? current)
    {
        var changed = new List<StatePath>();
        if (current is null)
        {
            return changed;
        }

        var currentFields = current.Root.Fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);
        foreach (var baselineField in baseline.Root.Fields)
        {
            if (!currentFields.TryGetValue(baselineField.Name, out var currentValue) || !baselineField.Value.ValueEquals(currentValue))
            {
                changed.Add(StatePath.ForField(baselineField.Name));
            }
        }

        foreach (var currentField in current.Root.Fields)
        {
            if (!baseline.Root.Fields.Any(field => string.Equals(field.Name, currentField.Name, StringComparison.Ordinal)))
            {
                changed.Add(StatePath.ForField(currentField.Name));
            }
        }

        return changed;
    }
}