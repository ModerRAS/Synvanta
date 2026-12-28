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
/// authoritative reward-receipt <see cref="EventUpdate"/> whose ledger is the unique legal
/// confirmation transition from the current ledger (only InFlight/Unknown to Confirmed);
/// otherwise it reports NeedMoreEvidence (or Indeterminate at the deadline / when evidence is malformed).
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
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && set.Path == CyclicNoteEvaluationContracts.LedgerJsonPath)
            || observation.NormalizedUpdates.Any(static update => CyclicNoteRewardReceipt.IsReceiptEvent(update));
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != CyclicNoteEvaluationContracts.EvaluateAction
            || !CyclicNoteEvaluationValues.TryReadArguments(context.Action.Parameters, out var batchId, out var periodKey, out var taskId) || periodKey is null
            || !CyclicNoteEvaluationValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedLedgerJson, out _))
            return Indeterminate("CyclicNoteActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!CyclicNoteEvaluationStateMapper.TryToLedger(context.Baseline.GameState, out var baseline)
            || !CyclicNoteEvaluationStateMapper.TryToLedger(context.Current.GameState, out var currentLedger))
            return Indeterminate("CyclicNoteLedgerUnavailable", "Baseline or current cyclic-note ledger state is unavailable.");
        if (MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptCodec.Serialize(baseline) != expectedLedgerJson)
            return Indeterminate("CyclicNoteBaselineContradiction", "Baseline ledger does not match the expected effect.");
        var receiptResult = EvaluateReceipts(context, batchId, periodKey, taskId, expectedLedgerJson, currentLedger!);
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
                [new DecisionReason("CyclicNoteLedgerChangedUnverified", "A correlated ledger snapshot changed, but no authoritative reward receipt proves it.")],
                context.UnexpectedlyChangedPaths, ids, []);
        }
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            EffectObservation.NotObserved, CausalityAssessment.NotAssessed,
            [new DecisionReason("CyclicNoteNoAuthoritativeReceipt", "No authoritative reward receipt was observed for this evaluation.")],
            context.UnexpectedlyChangedPaths, [], []);
    }

    private static VerificationResult? EvaluateReceipts(VerificationContext context, long batchId, string periodKey, long taskId, string expectedLedgerJson, MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptLedger currentLedger)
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
                if (update is not EventUpdate eventUpdate || !CyclicNoteRewardReceipt.IsReceiptEvent(eventUpdate)) continue;
                sawCandidate = true;
                if (!CyclicNoteRewardReceipt.TryRead(eventUpdate, batchId, periodKey, taskId, out var outcome, out var receiptId, out var ledgerJson))
                    return Indeterminate("CyclicNoteReceiptMalformed", "A receipt event for this action does not strictly match the action arguments and canonical ledger.");
                receipts.Add((observation.Id, outcome, receiptId, ledgerJson));
            }
        }
        if (!sawCandidate) return null;
        // Conflict is judged on the receipt itself (outcome, receipt id, ledger), not on which
        // observation carried it: the same strict receipt observed more than once is one receipt.
        var distinct = receipts.Select(static receipt => (receipt.Outcome, receipt.ReceiptId, receipt.LedgerJson)).Distinct().ToArray();
        if (distinct.Length > 1)
            return Indeterminate("CyclicNoteConflictingReceipts", "Conflicting authoritative receipts were observed for this action.");
        var receipt = receipts[0];
        var supportingIds = receipts.Where(candidate => candidate.Outcome == receipt.Outcome && candidate.ReceiptId == receipt.ReceiptId && candidate.LedgerJson == receipt.LedgerJson)
            .Select(static candidate => candidate.Id).Distinct().ToArray();
        if (context.UnexpectedlyChangedPaths.Count > 0)
            return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
                EffectObservation.Unknown, CausalityAssessment.Unproven,
                [new DecisionReason("CyclicNoteReceiptUnexpectedPaths", "Unexpected state paths changed alongside the receipt, so the receipt alone cannot confirm the evaluation.")],
                context.UnexpectedlyChangedPaths, supportingIds, []);
        if (receipt.Outcome == CyclicNoteRewardReceipt.GrantedOutcome)
        {
            if (receipt.LedgerJson == expectedLedgerJson)
                return Indeterminate("CyclicNoteReceiptLedgerUnchanged", "A granted receipt reports the baseline ledger, so no transition is proven.");
            if (!TryValidateConfirmationTransition(currentLedger, receipt.LedgerJson, batchId, periodKey, taskId))
                return Indeterminate("CyclicNoteReceiptIllegalTransition", "The receipt ledger is not the unique legal InFlight/Unknown to Confirmed transition from the current cyclic-note ledger.");
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved, CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("CyclicNoteReceiptConfirmed", "A strict authoritative receipt proves the expected ledger transition.")],
                [], supportingIds, [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", batchId, periodKey, taskId, receipt.ReceiptId, receipt.LedgerJson), supportingIds)]);
        }
        // A rejection is only paired with an unchanged ledger: it must report both the baseline
        // and the current ledger, so a receipt that moved the ledger cannot fail the evaluation.
        if (receipt.LedgerJson != expectedLedgerJson || receipt.LedgerJson != MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptCodec.Serialize(currentLedger))
            return Indeterminate("CyclicNoteReceiptLedgerChangedOnRejection", "A rejected receipt reports a ledger different from the baseline or current ledger.");
        return new VerificationResult(VerificationVerdict.Failed, EffectObservation.NotObserved, CausalityAssessment.ProvenByAuthoritativeLink,
            [new DecisionReason("CyclicNoteReceiptRejected", "A strict authoritative receipt rejects the reward for this action.")],
            [], supportingIds, [new VerificationProof(VerificationProofKind.AuthoritativeRejection, ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", batchId, periodKey, taskId, receipt.ReceiptId, receipt.LedgerJson), supportingIds)]);
    }

    /// <summary>
    /// Shared with <see cref="CyclicNoteReceiptConfirmation"/>: the receipt ledger must deserialize,
    /// both ledgers must be valid, the target entry must exist in the current ledger, and the
    /// receipt ledger must be exactly the unique <c>SettleInFlight</c>/<c>ResolveUnknown</c> to
    /// Confirmed transition from the current ledger. Any deletion, rollback, insertion or
    /// unrelated entry change therefore fails, as do Pending/BusinessRejected/Abandoned/Confirmed targets.
    /// </summary>
    private static bool TryValidateConfirmationTransition(MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptLedger current, string receiptLedgerJson, long batchId, string periodKey, long taskId)
    {
        if (!MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptCodec.TryDeserialize(receiptLedgerJson, out var receiptLedger, out _)
            || receiptLedger is null || !MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptRules.IsValid(current)
            || !MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptRules.IsValid(receiptLedger)) return false;
        var target = current.Entries.FirstOrDefault(entry => entry is not null && entry.Key.Equals(new MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptKey(batchId, periodKey, taskId)));
        if (target is null) return false;
        MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptTransition transition = target.Phase switch
        {
            MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptPhase.InFlight => MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptRules.SettleInFlight(current, target.AttemptId, MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptOutcome.Confirmed),
            MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptPhase.Unknown => MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptRules.ResolveUnknown(current, target.AttemptId, MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptOutcome.Confirmed),
            _ => new(false, "cyclic-note-attempt-not-confirmable", current),
        };
        return transition.Accepted && receiptLedger.Equals(transition.State);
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
