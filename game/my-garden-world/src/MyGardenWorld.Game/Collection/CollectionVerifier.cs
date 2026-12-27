using MyGardenWorld.Rules.Collection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Collection;

/// <summary>
/// Confirms a collection claim only through a full snapshot correlated to the action whose same line retains
/// all prior recvIds and newly contains at least one candidate tier recorded in the durable expected effect.
/// </summary>
public sealed class CollectionVerifier : IActionVerifier
{
    public PolicyRef Policy => CollectionGameContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == CollectionGameContracts.ClaimAction
            && CollectionGameValues.TryReadType(action.Parameters, out var type, out _)
            ? [CollectionGameContracts.LinePath(type)]
            : [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        if (observation.ActionId == action.Id)
        {
            return true;
        }

        if (observation.NormalizedUpdates.Any(static update => update is FullSnapshot))
        {
            return true;
        }

        var affected = DeclareAffectedPaths(action);
        return observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && affected.Contains(set.Path));
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != CollectionGameContracts.ClaimAction
            || !CollectionGameValues.TryReadType(context.Action.Parameters, out var type, out _)
            || !CollectionGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedType, out var candidates, out _)
            || type != expectedType)
        {
            return Indeterminate("CollectionActionArgumentsInvalid", "The action parameters or expected effect do not describe one valid supported collection type.");
        }

        if (!CollectionGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !CollectionGameStateMapper.TryToSnapshot(context.Current.GameState, out var current))
        {
            return Indeterminate("CollectionStateUnavailable", "The baseline or current collection projection could not be read.");
        }

        var beforeRecvIds = baseline.Line(type).RecvIds;
        if (candidates.Any(beforeRecvIds.Contains))
        {
            return Indeterminate("CollectionBaselineContradiction", "An expected candidate tier was already claimed in the baseline.");
        }

        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsConfirmedSnapshot(observation, type, candidates, beforeRecvIds))
            .ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(
                VerificationVerdict.Confirmed,
                EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("CollectionTransitionConfirmed", "A correlated authoritative full snapshot adds a same-line candidate tier without removing prior ids.")],
                context.UnexpectedlyChangedPaths,
                ids,
                [new VerificationProof(
                    VerificationProofKind.AuthoritativeSuccess,
                    "A full collection snapshot returned under this action id contains newly claimed candidate tier evidence.",
                    ids)]);
        }

        var currentEvidence = CollectionClaimPlanner.SummarizeResponse(
            null, CollectionGameStateMapper.ToSyncValue(current), type, candidates, beforeRecvIds);
        var observed = currentEvidence.Confirmed;
        return new VerificationResult(
            context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            observed ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            observed ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(
                observed ? "CollectionExpectedStateUnlinked" : "CollectionExpectedStateNotObserved",
                observed
                    ? "Expected newly claimed collection tier evidence is visible, but no correlated observation proves this action caused it."
                    : "No new expected collection tier with all prior ids retained has been observed.")],
            context.UnexpectedlyChangedPaths,
            [],
            []);
    }

    private static bool ContainsConfirmedSnapshot(
        ObservationRecord observation,
        long type,
        IReadOnlyList<long> candidates,
        IReadOnlyList<long> beforeRecvIds)
    {
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is FullSnapshot snapshot
                && CollectionGameStateMapper.TryToSnapshot(snapshot.State, out var observed))
            {
                var evidence = CollectionClaimPlanner.SummarizeResponse(
                    null, CollectionGameStateMapper.ToSyncValue(observed), type, candidates, beforeRecvIds);
                if (evidence.Confirmed)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate,
        EffectObservation.Unknown,
        CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)],
        [],
        [],
        []);
}
