using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Write-intent-first local coordinator for one flower-rack make attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or authoritative
/// rack-state evidence. It never sends a request, observes a receipt or confirms a make; invalid stored
/// state or IO failures report Unavailable without writing anything.
/// </summary>
public static class FlowerRackMakeAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        ArtDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(IFlowerRackMakeAttemptStore store, long attemptId, string dayKey, long artId, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerRackMakeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == FlowerRackMakeAttemptFileStatus.Valid ? read.Ledger! : FlowerRackMakeAttemptLedger.Empty;
        var transition = FlowerRackMakeAttemptRules.Reserve(current, attemptId, dayKey, artId, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "flower-rack-make-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "flower-rack-make-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "flower-rack-make-attempt-art-day-already-attempted" => CoordinatorOutcome.ArtDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State!) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(IFlowerRackMakeAttemptStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackMakeAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackMakeAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-make-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State!) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(IFlowerRackMakeAttemptStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackMakeAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackMakeAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-make-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State!) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(IFlowerRackMakeAttemptStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackMakeAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackMakeAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-make-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State!) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(IFlowerRackMakeAttemptStore store, long attemptId, FlowerRackMakeRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackMakeAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackMakeAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-make-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State!) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(IFlowerRackMakeAttemptStore store, FlowerRackMakeAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackMakeAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
