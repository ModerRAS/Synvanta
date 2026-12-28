using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Game.Mail;

/// <summary>
/// Write-intent-first local coordinator for a single mail claim. It records a reservation in the attempt
/// file before any future dispatch decision, and marks Attempted only when a caller declares dispatch happened.
/// It never sends a request, observes a receipt or confirms a reward; invalid stored state or IO failures
/// report Unavailable without writing anything.
/// </summary>
public static class MailAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Attempted = 1,
        AlreadyRecorded = 2,
        NotReserved = 3,
        Unavailable = 4,
        IdNotIncreasing = 5,
    }

    public static CoordinatorOutcome Reserve(MailAttemptFileStore store, long attemptId, long msId, long allId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == MailAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == MailAttemptFileStatus.Valid ? read.Ledger! : MailAttemptLedger.Empty;
        var transition = MailAttemptRules.Reserve(current, attemptId, new MailAttemptKey(msId, allId));
        if (!transition.Accepted)
        {
            if (transition.Reason == "mail-attempt-id-not-increasing") return CoordinatorOutcome.IdNotIncreasing;
            return transition.Reason == "mail-attempt-target-already-recorded" || transition.Reason == "mail-attempt-id-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkAttempted(MailAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != MailAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = MailAttemptRules.MarkAttempted(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "mail-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Attempted : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(MailAttemptFileStore store, MailAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == MailAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
