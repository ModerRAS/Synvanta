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
public static class CyclicStoryReceiptConfirmation
{
    public enum AdoptionDecision
    {
        Adopt = 0,
        AlreadyAdopted = 1,
        Reject = 2,
    }

    public static AdoptionDecision Evaluate(CyclicStoryAttemptLedger current, VerificationResult result, EventUpdate receipt,
        long batchId, string periodKey, long orderIdx, [NotNullWhen(true)] out CyclicStoryAttemptLedger? adopted)
    {
        adopted = null;
        if (current is null || result is null || receipt is null)
            return AdoptionDecision.Reject;
        if (!CyclicStoryRewardReceipt.TryRead(receipt, batchId, periodKey, orderIdx, out var outcome, out var receiptId, out var ledgerJson)
            || outcome != CyclicStoryRewardReceipt.GrantedOutcome)
        {
            return AdoptionDecision.Reject;
        }
        var expectedBinding = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", batchId, periodKey, orderIdx, receiptId, ledgerJson);
        if (!ReceiptProofBinding.IsBound(result, expectedBinding))
            return AdoptionDecision.Reject;
        if (!CyclicStoryAttemptCodec.TryDeserialize(ledgerJson, out var receiptLedger, out _))
            return AdoptionDecision.Reject;
        if (receiptLedger is null || !CyclicStoryAttemptRules.IsValid(current) || !CyclicStoryAttemptRules.IsValid(receiptLedger))
            return AdoptionDecision.Reject;
        var targetKey = new CyclicStoryAttemptKey(batchId, periodKey, orderIdx);
        var target = current.Entries.FirstOrDefault(entry => entry is not null && entry.Key.Equals(targetKey));
        if (target is null)
            return AdoptionDecision.Reject;
        if (receiptLedger.Equals(current))
        {
            if (target.Phase != CyclicStoryAttemptPhase.Confirmed)
                return AdoptionDecision.Reject;
            adopted = current;
            return AdoptionDecision.AlreadyAdopted;
        }
        CyclicStoryAttemptTransition transition = target.Phase switch
        {
            CyclicStoryAttemptPhase.InFlight => CyclicStoryAttemptRules.SettleInFlight(current, target.AttemptId, CyclicStoryAttemptOutcome.Confirmed),
            CyclicStoryAttemptPhase.Unknown => CyclicStoryAttemptRules.ResolveUnknown(current, target.AttemptId, CyclicStoryAttemptOutcome.Confirmed),
            _ => new(false, "cyclic-story-attempt-not-confirmable", current),
        };
        if (!transition.Accepted || !receiptLedger.Equals(transition.State))
            return AdoptionDecision.Reject;
        adopted = receiptLedger;
        return AdoptionDecision.Adopt;
    }
}
