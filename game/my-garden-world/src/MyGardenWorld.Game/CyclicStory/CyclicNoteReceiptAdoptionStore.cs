using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Persists a verifier-confirmed receipt ledger into the local attempt file store.
/// Holds the store cooperative exclusive lease across read, evaluation and write/read-back so
/// a concurrent adopter cannot interleave. This is local bookkeeping only: it never sends a
/// request, observes a receipt or executes an action. Invalid stored state, a busy lease or
/// IO failures are reported without writing anything.
/// </summary>
public static class CyclicNoteReceiptAdoptionStore
{
    public enum AdoptionOutcome
    {
        Adopted = 0,
        AlreadyAdopted = 1,
        Rejected = 2,
        Unavailable = 3,
    }

    public static AdoptionOutcome TryAdopt(CyclicNoteAttemptFileStore store, VerificationResult result, EventUpdate receipt,
        long batchId, string periodKey, long taskId)
    {
        if (store is null || result is null || receipt is null)
            return AdoptionOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null)
            return AdoptionOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == CyclicNoteAttemptFileStatus.Invalid)
            return AdoptionOutcome.Unavailable;
        var current = read.Status == CyclicNoteAttemptFileStatus.Valid ? read.Ledger! : CyclicNoteAttemptLedger.Empty;
        var decision = CyclicNoteReceiptConfirmation.Evaluate(current, result, receipt, batchId, periodKey, taskId, out var adopted);
        return decision switch
        {
            CyclicNoteReceiptConfirmation.AdoptionDecision.Reject => AdoptionOutcome.Rejected,
            CyclicNoteReceiptConfirmation.AdoptionDecision.AlreadyAdopted => AdoptionOutcome.AlreadyAdopted,
            _ => TryWriteAndVerify(store, adopted!),
        };
    }

    private static AdoptionOutcome TryWriteAndVerify(CyclicNoteAttemptFileStore store, CyclicNoteAttemptLedger adopted)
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
        return read.Status == CyclicNoteAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(adopted)
            ? AdoptionOutcome.Adopted
            : AdoptionOutcome.Unavailable;
    }
}
