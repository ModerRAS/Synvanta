using System.Diagnostics.CodeAnalysis;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Decision-only adoption of a receipt ledger, re-verified from the raw observation.
// The caller-supplied verification result is never consulted: adoption extracts the receipt
// itself from an action-linked, applied observation, requires exactly one distinct strict
// receipt, and requires the receipt ledger to be the unique legal confirmation transition
// from the actual current ledger for the target attempt. This type performs no IO and
// never writes a ledger.
/// </summary>
public static class CyclicStoryReceiptConfirmation
{
    public enum AdoptionDecision
    {
        Adopt = 0,
        AlreadyAdopted = 1,
        Reject = 2,
    }

    public static AdoptionDecision Evaluate(CyclicStoryAttemptLedger current, Observation observation, ActionId expectedActionId,
        long batchId, string periodKey, long orderIdx, [NotNullWhen(true)] out CyclicStoryAttemptLedger? adopted)
    {
        adopted = null;
        if (current is null || observation is null
            || observation.Status is not (ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            || observation.ActionId != expectedActionId)
        {
            return AdoptionDecision.Reject;
        }
        string? outcome = null; string? receiptId = null; string? ledgerJson = null;
        var distinctReceipts = 0;
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is not EventUpdate eventUpdate || !CyclicStoryRewardReceipt.IsReceiptEvent(eventUpdate)) continue;
            if (!CyclicStoryRewardReceipt.TryRead(eventUpdate, batchId, periodKey, orderIdx, out var o, out var r, out var l))
                return AdoptionDecision.Reject;
            if (outcome is null) { outcome = o; receiptId = r; ledgerJson = l; distinctReceipts = 1; }
            else if (!string.Equals(o, outcome, StringComparison.Ordinal) || !string.Equals(r, receiptId, StringComparison.Ordinal)
                || !string.Equals(l, ledgerJson, StringComparison.Ordinal)) return AdoptionDecision.Reject;
        }
        if (distinctReceipts != 1 || outcome != CyclicStoryRewardReceipt.GrantedOutcome || receiptId is null || ledgerJson is null)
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
