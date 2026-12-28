using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Evaluation-only verifier. A local ledger transition alone is intent evidence, never proof that
/// a reward was granted by the server. Confirmed or Failed requires a strict, action-linked
/// authoritative reward-receipt <see cref="EventUpdate"/> whose ledger matches the current state;
/// otherwise it reports NeedMoreEvidence (or Indeterminate at the deadline / when evidence is malformed).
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
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && set.Path == CyclicStoryEvaluationContracts.LedgerJsonPath)
            || observation.NormalizedUpdates.Any(static update => CyclicStoryRewardReceipt.IsReceiptEvent(update));
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != CyclicStoryEvaluationContracts.EvaluateAction
            || !CyclicStoryEvaluationValues.TryReadArguments(context.Action.Parameters, out var batchId, out var periodKey, out var orderIdx) || periodKey is null
            || !CyclicStoryEvaluationValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedLedgerJson, out _))
            return Indeterminate("CyclicStoryActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!CyclicStoryEvaluationStateMapper.TryToLedger(context.Baseline.GameState, out var baseline)
            || !CyclicStoryEvaluationStateMapper.TryToLedger(context.Current.GameState, out var currentLedger))
            return Indeterminate("CyclicStoryLedgerUnavailable", "Baseline or current cyclic-story ledger state is unavailable.");
        if (MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(baseline) != expectedLedgerJson)
            return Indeterminate("CyclicStoryBaselineContradiction", "Baseline ledger does not match the expected effect.");
        var receiptResult = EvaluateReceipts(context, batchId, periodKey, orderIdx, expectedLedgerJson,
            MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(currentLedger));
        if (receiptResult is not null) return receiptResult;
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

    private static VerificationResult? EvaluateReceipts(VerificationContext context, long batchId, string periodKey, long orderIdx, string expectedLedgerJson, string currentLedgerJson)
    {
        var receipts = new List<(ObservationId Id, string Outcome, string ReceiptId, string LedgerJson)>();
        var sawCandidate = false;
        foreach (var observation in context.Observations)
        {
            if (observation.ActionId != context.Action.Id
                || observation.Status is not (ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange))
                continue;
            foreach (var update in observation.NormalizedUpdates)
            {
                if (update is not EventUpdate eventUpdate || !CyclicStoryRewardReceipt.IsReceiptEvent(eventUpdate)) continue;
                sawCandidate = true;
                if (!CyclicStoryRewardReceipt.TryRead(eventUpdate, batchId, periodKey, orderIdx, out var outcome, out var receiptId, out var ledgerJson))
                    return Indeterminate("CyclicStoryReceiptMalformed", "A receipt event for this action does not strictly match the action arguments and canonical ledger.");
                receipts.Add((observation.Id, outcome, receiptId, ledgerJson));
            }
        }
        if (!sawCandidate) return null;
        if (receipts.Distinct().Count() > 1)
            return Indeterminate("CyclicStoryConflictingReceipts", "Conflicting authoritative receipts were observed for this action.");
        var receipt = receipts[0];
        if (context.UnexpectedlyChangedPaths.Count > 0)
            return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
                EffectObservation.Unknown, CausalityAssessment.Unproven,
                [new DecisionReason("CyclicStoryReceiptUnexpectedPaths", "Unexpected state paths changed alongside the receipt, so the receipt alone cannot confirm the evaluation.")],
                context.UnexpectedlyChangedPaths, [receipt.Id], []);
        if (receipt.LedgerJson != currentLedgerJson)
            return Indeterminate("CyclicStoryReceiptCurrentMismatch", "Receipt ledger does not match the current cyclic-story ledger state.");
        if (receipt.Outcome == CyclicStoryRewardReceipt.GrantedOutcome)
        {
            if (receipt.LedgerJson == expectedLedgerJson)
                return Indeterminate("CyclicStoryReceiptLedgerUnchanged", "A granted receipt reports the baseline ledger, so no transition is proven.");
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("CyclicStoryReceiptConfirmed", "A strict authoritative receipt proves the expected ledger transition.")],
                [], [receipt.Id], [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", batchId, periodKey, orderIdx, receipt.ReceiptId, receipt.LedgerJson), [receipt.Id])]);
        }
        if (receipt.LedgerJson != expectedLedgerJson)
            return Indeterminate("CyclicStoryReceiptLedgerChangedOnRejection", "A rejected receipt reports a ledger different from the baseline.");
        return new VerificationResult(VerificationVerdict.Failed, EffectObservation.NotObserved, CausalityAssessment.ProvenByAuthoritativeLink,
            [new DecisionReason("CyclicStoryReceiptRejected", "A strict authoritative receipt rejects the reward for this action.")],
            [], [receipt.Id], [new VerificationProof(VerificationProofKind.AuthoritativeRejection, ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", batchId, periodKey, orderIdx, receipt.ReceiptId, receipt.LedgerJson), [receipt.Id])]);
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