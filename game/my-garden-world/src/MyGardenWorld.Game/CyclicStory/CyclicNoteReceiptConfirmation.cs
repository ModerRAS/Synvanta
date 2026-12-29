using System.Diagnostics.CodeAnalysis;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Decision-only adoption of a cyclic-note receipt ledger, re-verified from the raw observation.
// The caller-supplied verification result is never consulted: adoption extracts the receipt
// itself from an action-linked, applied observation, requires exactly one distinct strict
// receipt, and requires the receipt ledger to be the unique legal confirmation transition
// from the actual current ledger for the target attempt. This type performs no IO and
// never writes a ledger.
/// </summary>
public static class CyclicNoteReceiptConfirmation
{
    public enum AdoptionDecision
    {
        Adopt = 0,
        AlreadyAdopted = 1,
        Reject = 2,
    }

    public static AdoptionDecision Evaluate(CyclicNoteAttemptLedger current, Observation observation, ActionId expectedActionId,
        long batchId, string periodKey, long taskId, [NotNullWhen(true)] out CyclicNoteAttemptLedger? adopted)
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
            if (update is not EventUpdate eventUpdate || !CyclicNoteRewardReceipt.IsReceiptEvent(eventUpdate)) continue;
            if (!CyclicNoteRewardReceipt.TryRead(eventUpdate, batchId, periodKey, taskId, out var o, out var r, out var l))
                return AdoptionDecision.Reject;
            if (outcome is null) { outcome = o; receiptId = r; ledgerJson = l; distinctReceipts = 1; }
            else if (!string.Equals(o, outcome, StringComparison.Ordinal) || !string.Equals(r, receiptId, StringComparison.Ordinal)
                || !string.Equals(l, ledgerJson, StringComparison.Ordinal)) return AdoptionDecision.Reject;
        }
        if (distinctReceipts != 1 || outcome != CyclicNoteRewardReceipt.GrantedOutcome || receiptId is null || ledgerJson is null)
            return AdoptionDecision.Reject;
        if (!CyclicNoteAttemptCodec.TryDeserialize(ledgerJson, out var receiptLedger, out _))
            return AdoptionDecision.Reject;
        if (receiptLedger is null) return AdoptionDecision.Reject;
        // The legal-confirmation decision is owned solely by the Rules entry point;
        // this class only parses the receipt strictly (above) and maps its result.
        if (!CyclicNoteAttemptRules.TryApplyReceiptConfirmation(current, receiptLedger, new CyclicNoteAttemptKey(batchId, periodKey, taskId), out _, out var alreadyAdopted))
            return AdoptionDecision.Reject;
        if (alreadyAdopted)
        {
            adopted = current;
            return AdoptionDecision.AlreadyAdopted;
        }
        adopted = receiptLedger;
        return AdoptionDecision.Adopt;
    }
}
