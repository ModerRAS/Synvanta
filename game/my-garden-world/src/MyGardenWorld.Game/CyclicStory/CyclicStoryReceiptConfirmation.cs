using System.Diagnostics.CodeAnalysis;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Decision-only adoption of a receipt ledger after verifier confirmation.
/// The receipt ledger is adopted only when the verification result is Confirmed with an
/// AuthoritativeSuccess proof and the receipt strictly matches the evaluated target.
/// This type performs no IO and never writes a ledger; callers decide what to persist.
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
        if (result.Verdict != VerificationVerdict.Confirmed
            || !result.Proofs.Any(proof => proof.Kind == VerificationProofKind.AuthoritativeSuccess))
        {
            return AdoptionDecision.Reject;
        }
        if (!CyclicStoryRewardReceipt.TryRead(receipt, batchId, periodKey, orderIdx, out var outcome, out _, out var ledgerJson)
            || outcome != CyclicStoryRewardReceipt.GrantedOutcome)
        {
            return AdoptionDecision.Reject;
        }
        if (!CyclicStoryAttemptCodec.TryDeserialize(ledgerJson, out var receiptLedger, out _))
            return AdoptionDecision.Reject;
        if (receiptLedger is null || receiptLedger.Equals(current))
        {
            adopted = current;
            return AdoptionDecision.AlreadyAdopted;
        }
        adopted = receiptLedger;
        return AdoptionDecision.Adopt;
    }
}
