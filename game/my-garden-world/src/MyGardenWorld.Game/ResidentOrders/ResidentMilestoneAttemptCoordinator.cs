using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// Write-intent-first local coordinator for one planned milestone claim (R-13). It records a reservation
/// in the attempt file before any future dispatch decision, and advances phases only when a caller
/// declares dispatch or confirmation happened. It never sends a request, observes a receipt or
/// confirms a claim; invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class ResidentMilestoneAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        AlreadyRecorded = 3,
        NotReserved = 4,
        NotPending = 5,
        Unavailable = 6,
    }

    public static CoordinatorOutcome Reserve(ResidentMilestoneAttemptFileStore store, long attemptId, int target)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == ResidentMilestoneAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == ResidentMilestoneAttemptFileStatus.Valid ? read.Ledger! : ResidentMilestoneAttemptLedger.Empty;
        var transition = ResidentMilestoneAttemptRules.Reserve(current, attemptId, target);
        if (!transition.Accepted)
            return transition.Reason is "resident-milestone-attempt-id-already-recorded" or "resident-milestone-attempt-target-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(ResidentMilestoneAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentMilestoneAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentMilestoneAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "resident-milestone-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(ResidentMilestoneAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentMilestoneAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentMilestoneAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "resident-milestone-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(ResidentMilestoneAttemptFileStore store, ResidentMilestoneAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        var read = store.Read();
        return read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}