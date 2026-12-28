using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Evaluation-only verifier. A local ledger transition is intent evidence, never proof that a
/// reward was granted by the server, so this verifier never returns Confirmed or Failed; it
/// reports at most NeedMoreEvidence (or Indeterminate at the deadline / when evidence is malformed).
/// </summary>
public sealed class CyclicStoryVerifier : IActionVerifier
{
    public PolicyRef Policy => CyclicStoryEvaluationContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == CyclicStoryEvaluationContracts.EvaluateAction
            ? [CyclicStoryEvaluationContracts.LedgerJsonPath] : [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action); ArgumentNullException.ThrowIfNull(observation); ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id
            || observation.NormalizedUpdates.Any(static update => update is FullSnapshot)
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && set.Path == CyclicStoryEvaluationContracts.LedgerJsonPath);
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != CyclicStoryEvaluationContracts.EvaluateAction
            || !CyclicStoryEvaluationValues.TryReadArguments(context.Action.Parameters)
            || !CyclicStoryEvaluationValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedLedgerJson, out _))
            return Indeterminate("CyclicStoryActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!CyclicStoryEvaluationStateMapper.TryToLedger(context.Baseline.GameState, out var baseline)
            || !CyclicStoryEvaluationStateMapper.TryToLedger(context.Current.GameState, out _))
            return Indeterminate("CyclicStoryLedgerUnavailable", "Baseline or current cyclic-story ledger state is unavailable.");
        if (MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(baseline) != expectedLedgerJson)
            return Indeterminate("CyclicStoryBaselineContradiction", "Baseline ledger does not match the expected effect.");
        var linkedChanged = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsChangedSnapshot(observation, expectedLedgerJson)).ToArray();
        if (linkedChanged.Length > 0)
        {
            var ids = linkedChanged.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
                EffectObservation.NotObserved, CausalityAssessment.Unproven,
                [new DecisionReason("CyclicStoryLedgerChangedUnverified", "A correlated ledger snapshot changed, but no authoritative reward receipt proves it.")],
                context.UnexpectedlyChangedPaths, ids, []);
        }
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            EffectObservation.NotObserved, CausalityAssessment.NotAssessed,
            [new DecisionReason("CyclicStoryNoAuthoritativeReceipt", "No authoritative reward receipt was observed for this evaluation.")],
            context.UnexpectedlyChangedPaths, [], []);
    }

    private static bool ContainsChangedSnapshot(ObservationRecord observation, string baselineLedgerJson)
    {
        foreach (var update in observation.NormalizedUpdates)
            if (update is FullSnapshot snapshot && CyclicStoryEvaluationStateMapper.TryToLedger(snapshot.State, out var ledger)
                && MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(ledger) != baselineLedgerJson) return true;
        return false;
    }

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}