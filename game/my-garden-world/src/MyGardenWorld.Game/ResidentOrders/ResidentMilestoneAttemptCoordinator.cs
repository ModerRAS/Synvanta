using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// Write-intent-first local coordinator for one resident-milestone attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative outcome. It never sends a request, observes a receipt or confirms a reward; invalid
/// stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class ResidentMilestoneAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        Rejected = 3,
        AlreadyRecorded = 4,
        TierAlreadyAttempted = 5,
        CycleLimit = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(ResidentMilestoneAttemptFileStore store, long attemptId, string dayKey, int target, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == ResidentMilestoneAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == ResidentMilestoneAttemptFileStatus.Valid ? read.Ledger! : ResidentMilestoneAttemptLedger.Empty;
        var transition = ResidentMilestoneAttemptRules.Reserve(current, attemptId, dayKey, target, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "resident-milestone-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "resident-milestone-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "resident-milestone-attempt-tier-already-attempted" => CoordinatorOutcome.TierAlreadyAttempted,
                "resident-milestone-attempt-cycle-limit" => CoordinatorOutcome.CycleLimit,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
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

    public static CoordinatorOutcome MarkRejected(ResidentMilestoneAttemptFileStore store, long attemptId, ResidentMilestoneRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentMilestoneAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentMilestoneAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "resident-milestone-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(ResidentMilestoneAttemptFileStore store, ResidentMilestoneAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
