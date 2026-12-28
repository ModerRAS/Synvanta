using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>
/// Write-intent-first local coordinator for one free-water receive attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative free-water outcome. It never sends a request, observes a receipt or confirms a receipt;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class FreeWaterAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        SlotDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(FreeWaterAttemptFileStore store, long attemptId, string dayKey, long slotIndex, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FreeWaterAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var transition = FreeWaterAttemptRules.Reserve(read.Ledger ?? FreeWaterAttemptLedger.Empty, attemptId, dayKey, slotIndex, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "free-water-attempt-duplicate-attempt-id" => CoordinatorOutcome.AlreadyRecorded,
                "free-water-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "free-water-attempt-slot-day-already-attempted" => CoordinatorOutcome.SlotDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(FreeWaterAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FreeWaterAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = FreeWaterAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "free-water-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(FreeWaterAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FreeWaterAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = FreeWaterAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "free-water-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(FreeWaterAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FreeWaterAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = FreeWaterAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "free-water-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(FreeWaterAttemptFileStore store, long attemptId, FreeWaterRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FreeWaterAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = FreeWaterAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "free-water-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteVerified(FreeWaterAttemptFileStore store, FreeWaterAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == FreeWaterAttemptFileStatus.Valid && read.Ledger is not null
                && FreeWaterAttemptCodec.Serialize(read.Ledger) == FreeWaterAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
