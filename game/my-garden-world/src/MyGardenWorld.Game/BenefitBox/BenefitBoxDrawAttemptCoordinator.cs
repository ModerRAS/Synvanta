using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>
/// Write-intent-first local coordinator for one benefit-box draw attempt. It records a reservation
/// before any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative draw outcome. It never sends a request, observes a receipt or confirms a draw;
/// invalid stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class BenefitBoxDrawAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        DrawDayAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(BenefitBoxDrawAttemptFileStore store, long attemptId, string dayKey, long drawNo, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var transition = BenefitBoxDrawAttemptRules.Reserve(read.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, attemptId, dayKey, drawNo, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "benefit-box-draw-attempt-duplicate-attempt-id" => CoordinatorOutcome.AlreadyRecorded,
                "benefit-box-draw-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "benefit-box-draw-attempt-draw-day-already-attempted" => CoordinatorOutcome.DrawDayAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(BenefitBoxDrawAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != BenefitBoxDrawAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = BenefitBoxDrawAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "benefit-box-draw-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(BenefitBoxDrawAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != BenefitBoxDrawAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = BenefitBoxDrawAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "benefit-box-draw-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(BenefitBoxDrawAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != BenefitBoxDrawAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = BenefitBoxDrawAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "benefit-box-draw-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(BenefitBoxDrawAttemptFileStore store, long attemptId, BenefitBoxDrawRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != BenefitBoxDrawAttemptFileStatus.Valid) return CoordinatorOutcome.Unavailable;
        var transition = BenefitBoxDrawAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "benefit-box-draw-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteVerified(store, transition.State!) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteVerified(BenefitBoxDrawAttemptFileStore store, BenefitBoxDrawAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == BenefitBoxDrawAttemptFileStatus.Valid && read.Ledger is not null
                && BenefitBoxDrawAttemptCodec.Serialize(read.Ledger) == BenefitBoxDrawAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
