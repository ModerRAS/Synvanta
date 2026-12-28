using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

/// <summary>
/// Write-intent-first local coordinator for one video-reward attempt. It records a reservation before
/// any future dispatch decision and advances phases only when a caller declares dispatch or an
/// authoritative outcome. It never sends a request, observes a receipt or confirms a reward; invalid
/// stored state or IO failures report Unavailable without writing anything.
/// </summary>
public static class VideoRewardAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Pending = 1,
        Confirmed = 2,
        Rejected = 3,
        AlreadyRecorded = 4,
        NotReserved = 5,
        NotPending = 6,
        Unavailable = 7,
        IdNotIncreasing = 8,
    }

    public static CoordinatorOutcome Reserve(VideoRewardAttemptFileStore store, long attemptId, string dayKey, int shareId, long sentUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == VideoRewardAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == VideoRewardAttemptFileStatus.Valid ? read.Ledger! : VideoRewardAttemptLedger.Empty;
        var transition = VideoRewardAttemptRules.Reserve(current, attemptId, dayKey, shareId, sentUnixMs);
        if (!transition.Accepted)
        {
            if (transition.Reason == "video-reward-attempt-id-not-increasing") return CoordinatorOutcome.IdNotIncreasing;
            return transition.Reason == "video-reward-attempt-id-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkPending(VideoRewardAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != VideoRewardAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = VideoRewardAttemptRules.MarkPending(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "video-reward-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Pending : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(VideoRewardAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != VideoRewardAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = VideoRewardAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "video-reward-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkRejected(VideoRewardAttemptFileStore store, long attemptId, VideoRejectionCategory category)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != VideoRewardAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = VideoRewardAttemptRules.MarkRejected(read.Ledger, attemptId, category);
        if (!transition.Accepted)
            return transition.Reason == "video-reward-attempt-not-pending" ? CoordinatorOutcome.NotPending : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Rejected : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(VideoRewardAttemptFileStore store, VideoRewardAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == VideoRewardAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
