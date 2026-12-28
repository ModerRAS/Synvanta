using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Write-intent-first local coordinator for one flower-rack gold-collect attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative outcome. It never sends a request, observes a receipt or confirms a collect; invalid
/// stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class FlowerRackGoldCollectAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        CollectDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(FlowerRackGoldCollectAttemptFileStore store, long attemptId, string dayKey, string collectKey, int plannedMatureGold, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerRackGoldCollectAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == FlowerRackGoldCollectAttemptFileStatus.Valid ? read.Ledger! : FlowerRackGoldCollectAttemptLedger.Empty;
        var transition = FlowerRackGoldCollectAttemptRules.Reserve(current, attemptId, dayKey, collectKey, plannedMatureGold, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "flower-rack-gold-collect-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "flower-rack-gold-collect-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "flower-rack-gold-collect-attempt-collect-day-already-attempted" => CoordinatorOutcome.CollectDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(FlowerRackGoldCollectAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackGoldCollectAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackGoldCollectAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-gold-collect-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(FlowerRackGoldCollectAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackGoldCollectAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackGoldCollectAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-gold-collect-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(FlowerRackGoldCollectAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackGoldCollectAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackGoldCollectAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-gold-collect-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(FlowerRackGoldCollectAttemptFileStore store, long attemptId, FlowerRackGoldCollectRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != FlowerRackGoldCollectAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = FlowerRackGoldCollectAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "flower-rack-gold-collect-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(FlowerRackGoldCollectAttemptFileStore store, FlowerRackGoldCollectAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackGoldCollectAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
