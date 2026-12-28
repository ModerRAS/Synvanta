using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>
/// Write-intent-first local coordinator for one waterwheel bucket receive attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative water-drop outcome. It never sends a request, observes a receipt or confirms a receive;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class WaterwheelBucketAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        BucketDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(WaterwheelBucketAttemptFileStore store, long attemptId, string dayKey, long bucketNo, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == WaterwheelBucketAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == WaterwheelBucketAttemptFileStatus.Valid ? read.Ledger! : WaterwheelBucketAttemptLedger.Empty;
        var transition = WaterwheelBucketAttemptRules.Reserve(current, attemptId, dayKey, bucketNo, sentUnixMs);
        if (!transition.Accepted || transition.State is null)
        {
            return transition.Reason switch
            {
                "waterwheel-bucket-attempt-attempt-id-already-exists" => CoordinatorOutcome.AlreadyRecorded,
                "waterwheel-bucket-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "waterwheel-bucket-attempt-bucket-day-already-attempted" => CoordinatorOutcome.BucketDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(WaterwheelBucketAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WaterwheelBucketAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WaterwheelBucketAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "waterwheel-bucket-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(WaterwheelBucketAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WaterwheelBucketAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WaterwheelBucketAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "waterwheel-bucket-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(WaterwheelBucketAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WaterwheelBucketAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WaterwheelBucketAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "waterwheel-bucket-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(WaterwheelBucketAttemptFileStore store, long attemptId, WaterwheelBucketRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WaterwheelBucketAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WaterwheelBucketAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "waterwheel-bucket-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(WaterwheelBucketAttemptFileStore store, WaterwheelBucketAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == WaterwheelBucketAttemptFileStatus.Valid && read.Ledger is not null
                && WaterwheelBucketAttemptCodec.Serialize(read.Ledger) == WaterwheelBucketAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
