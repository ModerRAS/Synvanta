using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Confirms only a same-action full snapshot whose same group map moved from before to before + 1.</summary>
public sealed class AchievementVerifier : IActionVerifier
{
    public PolicyRef Policy => AchievementGameContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == AchievementGameContracts.ClaimAction
            ? [AchievementGameContracts.RecvMapPath]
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

        return observation.NormalizedUpdates.Any(static update => update is AbsoluteSet set && set.Path == AchievementGameContracts.RecvMapPath);
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != AchievementGameContracts.ClaimAction
            || !AchievementGameValues.TryReadTaskId(context.Action.Parameters, out var taskId, out _)
            || !AchievementGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedTaskId, out var group, out var before, out _)
            || taskId != expectedTaskId)
        {
            return Indeterminate("AchievementActionArgumentsInvalid", "The action parameters or expected effect do not describe one valid task id.");
        }

        if (!AchievementGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !AchievementGameStateMapper.TryToSnapshot(context.Current.GameState, out var current)
            || !baseline.RecvMap.TryGetValue(group, out var baselineCount)
            || baselineCount != before)
        {
            return Indeterminate("AchievementBaselineContradiction", "The baseline state cannot prove the expected before-count for this group.");
        }

        var expectedAfter = before + 1;
        var currentObserved = current.RecvMap.TryGetValue(group, out var currentCount) && currentCount == expectedAfter;
        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsExpectedSnapshot(observation, group, expectedAfter))
            .ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(
                VerificationVerdict.Confirmed,
                EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("AchievementTransitionConfirmed", "A correlated authoritative full snapshot proves same-group increment by exactly one.")],
                context.UnexpectedlyChangedPaths,
                ids,
                [new VerificationProof(
                    VerificationProofKind.AuthoritativeSuccess,
                    "A full achievement snapshot returned under this action id contains the expected same-group count transition.",
                    ids)]);
        }

        var verdict = context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence;
        return new VerificationResult(
            verdict,
            currentObserved ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            currentObserved ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(
                currentObserved ? "AchievementExpectedStateUnlinked" : "AchievementExpectedStateNotObserved",
                currentObserved
                    ? "The expected same-group count is visible, but no correlated observation proves this action caused it."
                    : "The expected same-group increment has not been observed.")],
            context.UnexpectedlyChangedPaths,
            [],
            []);
    }

    private static bool ContainsExpectedSnapshot(ObservationRecord observation, long group, long expectedAfter)
    {
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is FullSnapshot snapshot
                && AchievementGameStateMapper.TryToSnapshot(snapshot.State, out var observed)
                && observed.RecvMap.TryGetValue(group, out var count)
                && count == expectedAfter)
            {
                return true;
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
