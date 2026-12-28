using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Persists a receipt ledger adopted from a raw action-linked observation.
// Holds the store cooperative exclusive lease across read, re-verification and write/read-back
// so a concurrent adopter cannot interleave. Adoption re-verifies the observation itself;
// no caller-supplied verification result is consulted. This is local bookkeeping only: it
// never sends a request, observes a receipt or executes an action. Invalid stored state,
// a busy lease or IO failures are reported without writing anything.
/// </summary>
public static class CyclicStoryReceiptAdoptionStore
{
    public enum AdoptionOutcome
    {
        Adopted = 0,
        AlreadyAdopted = 1,
        Rejected = 2,
        Unavailable = 3,
    }

    public static AdoptionOutcome TryAdopt(CyclicStoryAttemptFileStore store, Observation observation, ActionId actionId,
        long batchId, string periodKey, long orderIdx)
    {
        if (store is null || observation is null)
            return AdoptionOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null)
            return AdoptionOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == CyclicStoryAttemptFileStatus.Invalid)
            return AdoptionOutcome.Unavailable;
        var current = read.Status == CyclicStoryAttemptFileStatus.Valid ? read.Ledger! : CyclicStoryAttemptLedger.Empty;
        var decision = CyclicStoryReceiptConfirmation.Evaluate(current, observation, actionId, batchId, periodKey, orderIdx, out var adopted);
        return decision switch
        {
            CyclicStoryReceiptConfirmation.AdoptionDecision.Reject => AdoptionOutcome.Rejected,
            CyclicStoryReceiptConfirmation.AdoptionDecision.AlreadyAdopted => AdoptionOutcome.AlreadyAdopted,
            _ => TryWriteAndVerify(store, adopted!),
        };
    }

    private static AdoptionOutcome TryWriteAndVerify(CyclicStoryAttemptFileStore store, CyclicStoryAttemptLedger adopted)
    {
        try
        {
            store.Write(adopted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return AdoptionOutcome.Unavailable;
        }
        var read = store.Read();
        return read.Status == CyclicStoryAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(adopted)
            ? AdoptionOutcome.Adopted
            : AdoptionOutcome.Unavailable;
    }
}
