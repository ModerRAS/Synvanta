using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>
/// Write-intent-first local coordinator for one pearl daily-free claim attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative ledger-day outcome. It never sends a request, observes a receipt or confirms a claim;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class PearlDailyFreeAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        DayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(PearlDailyFreeAttemptFileStore store, long attemptId, string dayKey, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == PearlDailyFreeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var transition = PearlDailyFreeAttemptRules.Reserve(read.Ledger ?? PearlDailyFreeAttemptLedger.Empty, attemptId, dayKey, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "pearl-daily-free-attempt-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "pearl-daily-free-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "pearl-daily-free-attempt-day-already-attempted" => CoordinatorOutcome.DayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return WriteAndVerify(store, transition.State!) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(PearlDailyFreeAttemptFileStore store, long attemptId) =>
        Advance(store, attemptId, state => PearlDailyFreeAttemptRules.MarkPending(state, attemptId),
            CoordinatorOutcome.Pending, CoordinatorOutcome.NotReserved);

    public static CoordinatorOutcome MarkConfirmed(PearlDailyFreeAttemptFileStore store, long attemptId) =>
        Advance(store, attemptId, state => PearlDailyFreeAttemptRules.MarkConfirmed(state, attemptId),
            CoordinatorOutcome.Confirmed, CoordinatorOutcome.NotPending);

    public static CoordinatorOutcome MarkLockedUnknown(PearlDailyFreeAttemptFileStore store, long attemptId) =>
        Advance(store, attemptId, state => PearlDailyFreeAttemptRules.MarkLockedUnknown(state, attemptId),
            CoordinatorOutcome.LockedUnknown, CoordinatorOutcome.NotPending);

    public static CoordinatorOutcome MarkRejected(PearlDailyFreeAttemptFileStore store, long attemptId, PearlDailyFreeRejectionCategory category) =>
        Advance(store, attemptId, state => PearlDailyFreeAttemptRules.MarkRejected(state, attemptId, category),
            CoordinatorOutcome.Rejected, CoordinatorOutcome.NotPending);

    private static CoordinatorOutcome Advance(PearlDailyFreeAttemptFileStore store, long attemptId,
        Func<PearlDailyFreeAttemptLedger, PearlDailyFreeAttemptTransition> transition,
        CoordinatorOutcome success, CoordinatorOutcome notFrom)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == PearlDailyFreeAttemptFileStatus.Invalid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var result = transition(read.Ledger);
        if (!result.Accepted) return notFrom;
        return WriteAndVerify(store, result.State!) ? success : CoordinatorOutcome.Unavailable;
    }

    private static bool WriteAndVerify(PearlDailyFreeAttemptFileStore store, PearlDailyFreeAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == PearlDailyFreeAttemptFileStatus.Valid && read.Ledger is not null
                && PearlDailyFreeAttemptCodec.Serialize(read.Ledger) == PearlDailyFreeAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
