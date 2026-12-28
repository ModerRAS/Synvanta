using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

/// <summary>
/// Write-intent-first local coordinator for one customer-order submit attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative order-board outcome. It never sends a request, observes a receipt or confirms a submit;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class CustomerOrderSubmitAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        NpcDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(CustomerOrderSubmitAttemptFileStore store, long attemptId, string dayKey, long npcId, string orderFingerprint, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == CustomerOrderSubmitAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == CustomerOrderSubmitAttemptFileStatus.Valid ? read.Ledger! : CustomerOrderSubmitAttemptLedger.Empty;
        var transition = CustomerOrderSubmitAttemptRules.Reserve(current, attemptId, dayKey, npcId, orderFingerprint, sentUnixMs);
        if (!transition.Accepted || transition.State is null)
        {
            return transition.Reason switch
            {
                "customer-order-submit-attempt-attempt-id-already-exists" => CoordinatorOutcome.AlreadyRecorded,
                "customer-order-submit-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "customer-order-submit-attempt-npc-day-already-attempted" => CoordinatorOutcome.NpcDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(CustomerOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != CustomerOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = CustomerOrderSubmitAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "customer-order-submit-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(CustomerOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != CustomerOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = CustomerOrderSubmitAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "customer-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(CustomerOrderSubmitAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != CustomerOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = CustomerOrderSubmitAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "customer-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(CustomerOrderSubmitAttemptFileStore store, long attemptId, CustomerOrderSubmitRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != CustomerOrderSubmitAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = CustomerOrderSubmitAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted || transition.State is null)
            return transition.Reason == "customer-order-submit-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(CustomerOrderSubmitAttemptFileStore store, CustomerOrderSubmitAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == CustomerOrderSubmitAttemptFileStatus.Valid && read.Ledger is not null
                && CustomerOrderSubmitAttemptCodec.Serialize(read.Ledger) == CustomerOrderSubmitAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
