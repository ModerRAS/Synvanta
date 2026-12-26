using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.State;

namespace Synvanta.Automation.Core.Replay;

/// <summary>Read-only audit replay. It depends only on IReplayDataSource and pure projectors; no write ports, executor, or adapters exist in this layer.</summary>
public sealed class ReplayEngine
{
    private readonly IReplayDataSource _dataSource;
    private readonly IStateProjector _projector;
    private readonly IClock _clock;

    public ReplayEngine(IReplayDataSource dataSource, IStateProjector projector, IClock clock)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
        _projector = projector ?? throw new ArgumentNullException(nameof(projector));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async ValueTask<ReplayReport> RunAsync(ReplayRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.From is not null && request.To is not null && request.From.Value.Value > request.To.Value.Value)
        {
            throw new ArgumentException("Replay From must not be later than To.", nameof(request));
        }

        var observations = await _dataSource.ListObservationsAsync(cancellationToken);
        var decisions = await _dataSource.ListDecisionsAsync(request.From, request.To, cancellationToken);
        var actions = await _dataSource.ListActionsAsync(cancellationToken);
        var transitions = await _dataSource.ListTransitionsAsync(null, cancellationToken);
        var verifications = await _dataSource.ListVerificationsAsync(null, cancellationToken);
        var checkpoints = await _dataSource.ListCheckpointsAsync(cancellationToken);
        var findings = new List<ReplayFinding>();
        var projections = new List<ReplayedProjection>();
        var byRevision = new Dictionary<long, StateProjection>();
        var bySequence = new Dictionary<long, StateProjection>();
        StateProjection? current = null;
        var replayed = 0;

        foreach (var observation in observations.OrderBy(static item => item.IngestSequence))
        {
            if (observation.Status == ObservationProcessingStatus.InvalidNormalization
                || observation.Schema is null || observation.Normalizer is null)
            {
                continue;
            }

            try
            {
                var normalized = new NormalizedObservation(
                    observation.Schema,
                    observation.RemotePosition,
                    observation.NormalizedUpdates,
                    observation.Normalizer);
                var decision = _projector.Decide(current, normalized, observation.Id);
                switch (decision)
                {
                    case ApplyProjection applied:
                        current = applied.Next;
                        break;
                    case QuarantineObservation quarantined when quarantined.NextProjection is not null:
                        current = quarantined.NextProjection;
                        break;
                    default:
                        break;
                }

                if (current is not null)
                {
                    replayed++;
                    byRevision[current.Revision.Value] = current;
                    bySequence[observation.IngestSequence] = current;
                    projections.Add(new ReplayedProjection(current.Revision, observation.IngestSequence, StateCheckpointHasher.Compute(current), current.Consistency == ConsistencyStatus.Consistent));
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                findings.Add(new ReplayFinding("ReplayProjectionFailed", "Error", $"Observation {observation.IngestSequence} could not be replayed: {exception.Message}", ObservationId: observation.Id));
            }
        }

        if (current is not null)
        {
            if (checkpoints.Count > 0)
            {
                // Match the repository's latest definition: newest projection revision first, then newest creation time.
                var latest = checkpoints.OrderByDescending(static item => item.Revision.Value).ThenByDescending(static item => item.CreatedAt.Value).First();
                if (!bySequence.TryGetValue(latest.ThroughIngestSequence, out var atCheckpoint))
                {
                    findings.Add(new ReplayFinding("ReplayCheckpointDivergence", "Error", $"Latest checkpoint references ingest sequence {latest.ThroughIngestSequence}, which is absent from the replayed observation prefix."));
                }
                else
                {
                    var checkpointHash = StateCheckpointHasher.Compute(atCheckpoint);
                    if (latest.ContentSha256 != checkpointHash || latest.Projection.Revision != atCheckpoint.Revision)
                    {
                        findings.Add(new ReplayFinding("ReplayCheckpointDivergence", "Error", $"Latest checkpoint revision/hash ({latest.Projection.Revision.Value}/{latest.ContentSha256}) differs from replayed projection at sequence {latest.ThroughIngestSequence} ({atCheckpoint.Revision.Value}/{checkpointHash})."));
                    }
                }
            }
            else
            {
                findings.Add(new ReplayFinding("ReplayCheckpointMissing", "Warning", "No persisted checkpoint exists; projection replay was still verified against observations."));
            }
        }

        var actionById = actions.ToDictionary(static item => item.Id);
        var transitionsByAction = transitions.GroupBy(static item => item.ActionId).ToDictionary(static group => group.Key, static group => (IReadOnlyList<ActionTransition>)group.OrderBy(static item => item.Sequence).ToArray());
        var verificationsByAction = verifications.GroupBy(static item => item.ActionId).ToDictionary(static group => group.Key, static group => (IReadOnlyList<VerificationRecord>)group.ToArray());
        var replayedDecisions = new List<ReplayedDecision>();
        var matchedDecisions = 0;

        foreach (var decision in decisions.OrderBy(static item => item.DecidedAt.Value).ThenBy(static item => item.Id.ToString()))
        {
            var valid = true;
            var detail = "recorded gate result is consistent with replayed facts";
            if (decision.Outcome == DecisionGateOutcome.Rejected)
            {
                if (decision.ActionId is not null || decision.Reasons.Count == 0)
                {
                    valid = false;
                    detail = "a rejected decision must have a reason and no admitted action";
                }
            }
            else
            {
                var baseRevision = decision.Proposal.BasedOnProjectionRevision.Value;
                if (decision.ActionId is null || !actionById.TryGetValue(decision.ActionId.Value, out var action))
                {
                    valid = false;
                    detail = "accepted decision has no persisted action";
                }
                else if (!byRevision.TryGetValue(baseRevision, out var atBase) || atBase.Consistency != ConsistencyStatus.Consistent)
                {
                    valid = false;
                    detail = $"no consistent replayed projection exists at base revision {baseRevision}";
                }
                else if (action.DecisionId != decision.Id || action.ActionType != decision.Proposal.ActionType || action.BasedOnRevision != decision.Proposal.BasedOnProjectionRevision || action.BasedOnObservationId != decision.Proposal.BasedOnObservationId)
                {
                    valid = false;
                    detail = "persisted action identity/base differs from its accepted proposal";
                }
            }

            if (!valid)
            {
                findings.Add(new ReplayFinding("ReplayDecisionInvalid", "Error", detail, DecisionId: decision.Id, ActionId: decision.ActionId));
            }
            else
            {
                matchedDecisions++;
            }

            replayedDecisions.Add(new ReplayedDecision(decision.Id, decision.Outcome, valid, detail, decision.ActionId));
        }

        foreach (var action in actions.OrderBy(static item => item.CreatedAt.Value))
        {
            var actionTransitions = transitionsByAction.TryGetValue(action.Id, out var list) ? list : [];
            var sequenceValid = actionTransitions.Count > 0;
            for (var index = 0; index < actionTransitions.Count; index++)
            {
                var transition = actionTransitions[index];
                if (transition.Sequence != index + 1 || !ActionStateMachine.IsLegalTransition(transition.From, transition.To))
                {
                    sequenceValid = false;
                    break;
                }

                if (index == 0 && transition.From != ActionStatus.Proposed)
                {
                    sequenceValid = false;
                    break;
                }

                if (index > 0 && actionTransitions[index - 1].To != transition.From)
                {
                    sequenceValid = false;
                    break;
                }
            }

            if (sequenceValid)
            {
                if (actionTransitions[^1].To != action.Status)
                {
                    sequenceValid = false;
                }
                foreach (var transition in actionTransitions.Take(actionTransitions.Count - 1))
                {
                    if (ActionStateMachine.IsTerminal(transition.To))
                    {
                        sequenceValid = false;
                        break;
                    }
                }

                var dispatches = actionTransitions.Count(static item => item.To == ActionStatus.Dispatched);
                if (dispatches != action.DispatchAttemptCount || dispatches > 1)
                {
                    sequenceValid = false;
                }
            }

            if (!sequenceValid)
            {
                findings.Add(new ReplayFinding("ReplayIllegalTransitionHistory", "Error", "Action transition history is not a contiguous legal path ending in the persisted status.", ActionId: action.Id));
            }

            var terminalWithoutVerification = action.Status is ActionStatus.Confirmed or ActionStatus.Failed;
            if (terminalWithoutVerification)
            {
                var records = verificationsByAction.TryGetValue(action.Id, out var verificationList) ? verificationList : [];
                if (action.LatestVerificationId is null || records.All(item => item.Id != action.LatestVerificationId))
                {
                    findings.Add(new ReplayFinding("ReplayMissingVerification", "Error", $"Terminal {action.Status} action has no persisted verification record.", ActionId: action.Id));
                }
                else
                {
                    var record = records.First(item => item.Id == action.LatestVerificationId);
                    var result = record.Result;
                    var guardOk = action.Status switch
                    {
                        ActionStatus.Confirmed => result.Verdict == VerificationVerdict.Confirmed
                            && result.ObservedEffects == EffectObservation.ExpectedStateObserved
                            && result.Causality is CausalityAssessment.ProvenByAuthoritativeLink or CausalityAssessment.ProvenByExplicitExclusion
                            && result.UnexpectedPaths.Count == 0,
                        ActionStatus.Failed => result.Verdict == VerificationVerdict.Failed
                            && result.Proofs.Any(static proof => proof.Kind is VerificationProofKind.AuthoritativeRejection or VerificationProofKind.NonExecution),
                        _ => true,
                    };
                    if (!guardOk)
                    {
                        findings.Add(new ReplayFinding("ReplayVerificationGuardViolation", "Error", "Persisted verification does not satisfy the hard verification guard for its terminal status.", ActionId: action.Id));
                    }
                }
            }
        }

        var mismatches = findings.Count(static finding => finding.Severity == "Error");
        return new ReplayReport(
            Guid.NewGuid(),
            _clock.UtcNow,
            request.From,
            request.To,
            ReadOnly: true,
            replayed,
            replayedDecisions.Count,
            matchedDecisions,
            actions.Count,
            mismatches,
            projections,
            replayedDecisions,
            findings);
    }
}
