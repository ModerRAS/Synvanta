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
public sealed class CyclicNoteVerifier : IActionVerifier
{
    public PolicyRef Policy => CyclicNoteEvaluationContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == CyclicNoteEvaluationContracts.EvaluateAction
            ? [CyclicNoteEvaluationContracts.LedgerJsonPath] : [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action); ArgumentNullException.ThrowIfNull(observation); ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id
            || observation.NormalizedUpdates.Any(static update => update is FullSnapshot)
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && set.Path == CyclicNoteEvaluationContracts.LedgerJsonPath);
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != CyclicNoteEvaluationContracts.EvaluateAction
            || !CyclicNoteEvaluationValues.TryReadArguments(context.Action.Parameters)
            || !CyclicNoteEvaluationValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedLedgerJson, out _))
            return Indeterminate("CyclicNoteActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!CyclicNoteEvaluationStateMapper.TryToLedger(context.Baseline.GameState, out var baseline)
            || !CyclicNoteEvaluationStateMapper.TryToLedger(context.Current.GameState, out _))
            return Indeterminate("CyclicNoteLedgerUnavailable", "Baseline or current cyclic-note ledger state is unavailable.");
        if (MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptCodec.Serialize(baseline) != expectedLedgerJson)
            return Indeterminate("CyclicNoteBaselineContradiction", "Baseline ledger does not match the expected effect.");
        var linkedChanged = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsChangedSnapshot(observation, expectedLedgerJson)).ToArray();
        if (linkedChanged.Length > 0)
        {
            var ids = linkedChanged.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
                EffectObservation.NotObserved, CausalityAssessment.Unproven,
                [new DecisionReason("CyclicNoteLedgerChangedUnverified", "A correlated ledger snapshot changed, but no authoritative reward receipt proves it.")],
                context.UnexpectedlyChangedPaths, ids, []);
        }
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            EffectObservation.NotObserved, CausalityAssessment.NotAssessed,
            [new DecisionReason("CyclicNoteNoAuthoritativeReceipt", "No authoritative reward receipt was observed for this evaluation.")],
            context.UnexpectedlyChangedPaths, [], []);
    }

    private static bool ContainsChangedSnapshot(ObservationRecord observation, string baselineLedgerJson)
    {
        foreach (var update in observation.NormalizedUpdates)
            if (update is FullSnapshot snapshot && CyclicNoteEvaluationStateMapper.TryToLedger(snapshot.State, out var ledger)
                && MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptCodec.Serialize(ledger) != baselineLedgerJson) return true;
        return false;
    }

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}
