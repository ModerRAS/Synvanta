using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>
/// Write-intent-first local coordinator for one planned pearl hire. It records a reservation in the attempt
/// file before any future dispatch decision, and advances phases only when a caller declares dispatch or
/// confirmation happened. It never sends a request, observes a receipt or confirms a hire; invalid stored
/// state or IO failures report Unavailable without writing anything.
/// </summary>
public static class PearlHireAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Reserved = 0,
        Attempted = 1,
        Confirmed = 2,
        AlreadyRecorded = 3,
        NotReserved = 4,
        NotAttempted = 5,
        Unavailable = 6,
        IdNotIncreasing = 7,
    }

    public static CoordinatorOutcome Reserve(PearlHireAttemptFileStore store, long attemptId, long cycleId, long candidateUid)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == PearlHireAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == PearlHireAttemptFileStatus.Valid ? read.Ledger! : PearlHireAttemptLedger.Empty;
        var transition = PearlHireAttemptRules.Reserve(current, attemptId, cycleId, candidateUid);
        if (!transition.Accepted)
        {
            if (transition.Reason == "pearl-hire-attempt-id-not-increasing") return CoordinatorOutcome.IdNotIncreasing;
            return transition.Reason is "pearl-hire-attempt-id-already-recorded" or "pearl-hire-attempt-cycle-already-recorded"
                ? CoordinatorOutcome.AlreadyRecorded
                : CoordinatorOutcome.Unavailable;
        }
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Reserved : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkAttempted(PearlHireAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != PearlHireAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = PearlHireAttemptRules.MarkAttempted(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "pearl-hire-attempt-not-reserved" ? CoordinatorOutcome.NotReserved : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Attempted : CoordinatorOutcome.Unavailable;
    }

    public static CoordinatorOutcome MarkConfirmed(PearlHireAttemptFileStore store, long attemptId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status != PearlHireAttemptFileStatus.Valid || read.Ledger is null) return CoordinatorOutcome.Unavailable;
        var transition = PearlHireAttemptRules.MarkConfirmed(read.Ledger, attemptId);
        if (!transition.Accepted)
            return transition.Reason == "pearl-hire-attempt-not-attempted" ? CoordinatorOutcome.NotAttempted : CoordinatorOutcome.Unavailable;
        return TryWriteAndVerify(store, transition.State) ? CoordinatorOutcome.Confirmed : CoordinatorOutcome.Unavailable;
    }

    private static bool TryWriteAndVerify(PearlHireAttemptFileStore store, PearlHireAttemptLedger next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == PearlHireAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(next);
    }
}
