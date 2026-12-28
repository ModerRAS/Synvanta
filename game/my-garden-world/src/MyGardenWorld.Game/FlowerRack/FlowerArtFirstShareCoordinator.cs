using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Write-intent-first local coordinator for one flower-art first share. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or authoritative
/// confirmation. It never sends a request, observes a receipt or confirms a reward; invalid stored state
/// or IO failures report Unavailable without writing anything.
/// </summary>
public static class FlowerArtFirstShareCoordinator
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
        LockedUnknown = 7,
        Rejected = 8,
    }

    public static CoordinatorOutcome Reserve(FlowerArtFirstShareFileStore store, long attemptId, string dayKey, long flowerArtId, int cycleAttempts)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerArtFirstShareFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == FlowerArtFirstShareFileStatus.Valid ? read.Ledger! : FlowerArtFirstShareLedger.Empty;
        var transition = FlowerArtFirstShareRules.Reserve(current, attemptId, dayKey, flowerArtId, cycleAttempts);
        if (!transition.Accepted)
            return transition.Reason is "flower-art-first-share-already-recorded" or "flower-art-first-share-attempt-id-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(FlowerArtFirstShareFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerArtFirstShareFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerArtFirstShareRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-art-first-share-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(FlowerArtFirstShareFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerArtFirstShareFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerArtFirstShareRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-art-first-share-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(FlowerArtFirstShareFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerArtFirstShareFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerArtFirstShareRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-art-first-share-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(FlowerArtFirstShareFileStore store, long attemptId, FlowerArtFirstShareRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerArtFirstShareFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerArtFirstShareRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "flower-art-first-share-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(FlowerArtFirstShareFileStore store, FlowerArtFirstShareLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == FlowerArtFirstShareFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
