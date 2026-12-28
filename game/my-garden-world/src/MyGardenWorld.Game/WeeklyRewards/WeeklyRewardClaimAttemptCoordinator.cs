using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>
/// Write-intent-first local coordinator for one weekly-reward claim attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative outcome. It never sends a request, observes a receipt or confirms a claim; invalid
/// stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class WeeklyRewardClaimAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        LockedUnknown = 3,
        Rejected = 4,
        AlreadyRecorded = 5,
        ClaimWeekAlreadyAttempted = 6,
        NotReserved = 7,
        NotPending = 8,
        Unavailable = 9,
        IdNotIncreasing = 10,
    }

    public static CoordinatorOutcome Reserve(WeeklyRewardClaimAttemptFileStore store, long attemptId, string weekKey, WeeklyRewardClaimFamily family, string claimKey, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == WeeklyRewardClaimAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == WeeklyRewardClaimAttemptFileStatus.Valid ? read.Ledger! : WeeklyRewardClaimAttemptLedger.Empty;
        var transition = WeeklyRewardClaimAttemptRules.Reserve(current, attemptId, weekKey, family, claimKey, sentUnixMs);
        if (!transition.Accepted)
        {
            return transition.Reason switch
            {
                "weekly-reward-claim-attempt-id-already-recorded" => CoordinatorOutcome.AlreadyRecorded,
                "weekly-reward-claim-attempt-id-not-increasing" => CoordinatorOutcome.IdNotIncreasing,
                "weekly-reward-claim-attempt-claim-week-already-attempted" => CoordinatorOutcome.ClaimWeekAlreadyAttempted,
                _ => CoordinatorOutcome.Unavailable,
            };
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(WeeklyRewardClaimAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WeeklyRewardClaimAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WeeklyRewardClaimAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "weekly-reward-claim-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(WeeklyRewardClaimAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WeeklyRewardClaimAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WeeklyRewardClaimAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "weekly-reward-claim-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkLockedUnknown(WeeklyRewardClaimAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WeeklyRewardClaimAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WeeklyRewardClaimAttemptRules.MarkLockedUnknown(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "weekly-reward-claim-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.LockedUnknown : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(WeeklyRewardClaimAttemptFileStore store, long attemptId, WeeklyRewardClaimRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != WeeklyRewardClaimAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = WeeklyRewardClaimAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "weekly-reward-claim-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(WeeklyRewardClaimAttemptFileStore store, WeeklyRewardClaimAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == WeeklyRewardClaimAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
