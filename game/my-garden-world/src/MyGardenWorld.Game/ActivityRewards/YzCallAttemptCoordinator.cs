using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// Write-intent-first local coordinator for the YzCall daily claim. It records a reservation in the attempt
/// file before any future dispatch decision, and marks Attempted only when a caller declares dispatch happened.
/// It never sends a request, observes a receipt or confirms a reward; invalid stored state or IO failures
/// report Unavailable without writing anything.
/// </summary>
public static class YzCallAttemptCoordinator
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

    public static CoordinatorOutcome Reserve(YzCallAttemptFileStore store, long attemptId, long batchId, DateOnly period)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == YzCallAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == YzCallAttemptFileStatus.Valid ? read.Ledger! : YzCallAttemptLedger.Empty;
        var transition = YzCallAttemptRules.Reserve(current, attemptId, new YzCallAttemptKey(batchId, period));
        if (!transition.Accepted)
        {
            if (transition.Reason == "yzcall-attempt-id-not-increasing") return CoordinatorOutcome.IdNotIncreasing;
            return transition.Reason == "yzcall-attempt-target-already-recorded" || transition.Reason == "yzcall-attempt-id-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkAttempted(YzCallAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != YzCallAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = YzCallAttemptRules.MarkAttempted(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "yzcall-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Attempted : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(YzCallAttemptFileStore store, YzCallAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == YzCallAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
