using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Write-intent-first local coordinator for one flower-rack sell attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative outcome. It never sends a request, observes a receipt or confirms a collect; invalid
/// stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class FlowerRackSellAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        SellDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(FlowerRackSellAttemptFileStore store, long attemptId, string dayKey, string sellKey, int plannedItemCount, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerRackSellAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == FlowerRackSellAttemptFileStatus.Valid ? read.Ledger! : FlowerRackSellAttemptLedger.Empty;
        var transition = FlowerRackSellAttemptRules.Reserve(current, attemptId, dayKey, sellKey, plannedItemCount, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "flower-rack-sell-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "flower-rack-sell-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "flower-rack-sell-attempt-sell-day-already-attempted" => CoordinatorOutcome.SellDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(FlowerRackSellAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackSellAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackSellAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-sell-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(FlowerRackSellAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackSellAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackSellAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-sell-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(FlowerRackSellAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackSellAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackSellAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-sell-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(FlowerRackSellAttemptFileStore store, long attemptId, FlowerRackSellRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackSellAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackSellAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-sell-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(FlowerRackSellAttemptFileStore store, FlowerRackSellAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackSellAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
