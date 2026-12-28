using System.Diagnostics.CodeAnalysis;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Decision-only adoption of a receipt ledger after verifier confirmation.
// The proof must be bound to this exact receipt (see <see cref="ReceiptProofBinding"/>) and the
// receipt ledger must be the unique legal confirmation transition from the actual current
// ledger for the target attempt. This type performs no IO and never writes a ledger.
/// </summary>
public static class CyclicNoteReceiptConfirmation
{
    public enum AdoptionDecision
    {
        Adopt = 0,
        AlreadyAdopted = 1,
        Reject = 2,
    }

    public static AdoptionDecision Evaluate(CyclicNoteAttemptLedger current, VerificationResult result, EventUpdate receipt,
        long batchId, string periodKey, long taskId, [NotNullWhen(true)] out CyclicNoteAttemptLedger? adopted)
    {
        adopted = null;
        if (current is null || result is null || receipt is null)
            return AdoptionDecision.Reject;
        if (!CyclicNoteRewardReceipt.TryRead(receipt, batchId, periodKey, taskId, out var outcome, out var receiptId, out var ledgerJson)
            || outcome != CyclicNoteRewardReceipt.GrantedOutcome)
        {
            return AdoptionDecision.Reject;
        }
        var expectedBinding = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", batchId, periodKey, taskId, receiptId, ledgerJson);
        if (!ReceiptProofBinding.IsBound(result, expectedBinding))
            return AdoptionDecision.Reject;
        if (!CyclicNoteAttemptCodec.TryDeserialize(ledgerJson, out var receiptLedger, out _))
            return AdoptionDecision.Reject;
        if (receiptLedger is null || !CyclicNoteAttemptRules.IsValid(current) || !CyclicNoteAttemptRules.IsValid(receiptLedger))
            return AdoptionDecision.Reject;
        var targetKey = new CyclicNoteAttemptKey(batchId, periodKey, taskId);
        var target = current.Entries.FirstOrDefault(entry => entry is not null && entry.Key.Equals(targetKey));
        if (target is null)
            return AdoptionDecision.Reject;
        if (receiptLedger.Equals(current))
        {
            if (target.Phase != CyclicNoteAttemptPhase.Confirmed)
                return AdoptionDecision.Reject;
            adopted = current;
            return AdoptionDecision.AlreadyAdopted;
        }
        CyclicNoteAttemptTransition transition = target.Phase switch
        {
            CyclicNoteAttemptPhase.InFlight => CyclicNoteAttemptRules.SettleInFlight(current, target.AttemptId, CyclicNoteAttemptOutcome.Confirmed),
            CyclicNoteAttemptPhase.Unknown => CyclicNoteAttemptRules.ResolveUnknown(current, target.AttemptId, CyclicNoteAttemptOutcome.Confirmed),
            _ => new(false, "cyclic-note-attempt-not-confirmable", current),
        };
        if (!transition.Accepted || !receiptLedger.Equals(transition.State))
            return AdoptionDecision.Reject;
        adopted = receiptLedger;
        return AdoptionDecision.Adopt;
    }
}
