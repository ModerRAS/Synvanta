using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// Write-intent-first local coordinator for one resident-order submit attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative order-board outcome. It never sends a request, observes a receipt or confirms a submit;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class ResidentOrderSubmitAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        OrderDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(ResidentOrderSubmitAttemptFileStore store, long attemptId, string dayKey, long boxId, string orderId, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == ResidentOrderSubmitAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == ResidentOrderSubmitAttemptFileStatus.Valid ? read.Ledger! : ResidentOrderSubmitAttemptLedger.Empty;
        var transition = ResidentOrderSubmitAttemptRules.Reserve(current, attemptId, dayKey, boxId, orderId, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "resident-order-submit-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "resident-order-submit-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "resident-order-submit-attempt-order-day-already-attempted" => CoordinatorOutcome.OrderDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(ResidentOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentOrderSubmitAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "resident-order-submit-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(ResidentOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentOrderSubmitAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "resident-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(ResidentOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentOrderSubmitAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "resident-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(ResidentOrderSubmitAttemptFileStore store, long attemptId, ResidentOrderSubmitRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != ResidentOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = ResidentOrderSubmitAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "resident-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(ResidentOrderSubmitAttemptFileStore store, ResidentOrderSubmitAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == ResidentOrderSubmitAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}