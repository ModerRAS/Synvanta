using System.Collections.Immutable;

namespace MyGardenWorld.Rules.GardenWater;

public enum WaterwheelBucketAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum WaterwheelBucketRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    BackoffExhausted = 2
}

public sealed record WaterwheelBucketAttemptEntry(
    long AttemptId,
    string DayKey,
    long BucketNo,
    long SentUnixMs,
    WaterwheelBucketAttemptPhase Phase,
    int Rejection);

public sealed record WaterwheelBucketAttemptLedger(ImmutableArray<WaterwheelBucketAttemptEntry> Entries)
{
    public static WaterwheelBucketAttemptLedger Empty => new(ImmutableArray<WaterwheelBucketAttemptEntry>.Empty);
}

public readonly record struct WaterwheelBucketAttemptTransition(
    bool Accepted,
    WaterwheelBucketAttemptLedger? State,
    string Reason)
{
    public static WaterwheelBucketAttemptTransition AcceptedState(WaterwheelBucketAttemptLedger state) => new(true, state, "");
    public static WaterwheelBucketAttemptTransition Rejected(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure default-off waterwheel bucket receive attempt lifecycle (W-09/W-10). A receive is reserved before any
/// future dispatch decision, then pending until authoritative water-drop evidence is declared. At most one
/// attempt per (dayKey, bucketNo): a rejected or unknown-locked bucket is never re-received that day.
/// Confirmation requires authoritative evidence declared by the caller. Pure only: no request.
/// </summary>
public static class WaterwheelBucketAttemptRules
{
    private const int MaxRetainedEntries = 500;

    public static bool IsValid(WaterwheelBucketAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxRetainedEntries) return false;
        var seen = new HashSet<long>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in state.Entries)
        {
            if (entry.AttemptId <= 0 || !seen.Add(entry.AttemptId)) return false;
            if (string.IsNullOrWhiteSpace(entry.DayKey) || entry.BucketNo <= 0 || entry.SentUnixMs < 0) return false;
            if (!seenKeys.Add(entry.DayKey + "\u0001" + entry.BucketNo)) return false;
            if (entry.Phase is not (WaterwheelBucketAttemptPhase.Reserved or WaterwheelBucketAttemptPhase.Pending or WaterwheelBucketAttemptPhase.Confirmed or WaterwheelBucketAttemptPhase.LockedUnknown or WaterwheelBucketAttemptPhase.Rejected)) return false;
            if (entry.Phase == WaterwheelBucketAttemptPhase.Rejected)
            {
                if (entry.Rejection is not (0 or 1 or 2)) return false;
            }
            else if (entry.Rejection != -1) return false;
        }
        return true;
    }

    public static WaterwheelBucketAttemptTransition Reserve(WaterwheelBucketAttemptLedger? state, long attemptId, string dayKey, long bucketNo, long sentUnixMs)
    {
        if (state is null || !IsValid(state)) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-state-invalid");
        if (attemptId <= 0) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-attempt-id-invalid");
        if (string.IsNullOrWhiteSpace(dayKey)) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-day-key-invalid");
        if (bucketNo <= 0) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-bucket-no-invalid");
        if (sentUnixMs < 0) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-sent-time-invalid");
        if (state.Entries.Any(e => e.AttemptId == attemptId)) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-attempt-id-already-exists");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.BucketNo == bucketNo))
            return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-bucket-day-already-attempted");
        if (state.Entries.Length >= MaxRetainedEntries)
            return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-ledger-full");
        var entries = state.Entries.Add(new WaterwheelBucketAttemptEntry(attemptId, dayKey, bucketNo, sentUnixMs, WaterwheelBucketAttemptPhase.Reserved, -1));
        var next = new WaterwheelBucketAttemptLedger(entries);
        if (!IsValid(next)) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-state-invalid");
        return WaterwheelBucketAttemptTransition.AcceptedState(next);
    }

    private static WaterwheelBucketAttemptTransition Transition(WaterwheelBucketAttemptLedger? state, long attemptId, WaterwheelBucketAttemptPhase from, WaterwheelBucketAttemptPhase to, int rejection, string notPhaseReason)
    {
        if (state is null || !IsValid(state)) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-state-invalid");
        var index = Find(state, attemptId);
        if (index < 0) return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-attempt-not-found");
        if (state.Entries[index].Phase != from) return WaterwheelBucketAttemptTransition.Rejected(notPhaseReason);
        var entries = state.Entries.SetItem(index, state.Entries[index] with { Phase = to, Rejection = rejection });
        return WaterwheelBucketAttemptTransition.AcceptedState(new WaterwheelBucketAttemptLedger(entries));
    }

    public static WaterwheelBucketAttemptTransition MarkPending(WaterwheelBucketAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, WaterwheelBucketAttemptPhase.Reserved, WaterwheelBucketAttemptPhase.Pending, -1, "waterwheel-bucket-attempt-not-reserved");

    public static WaterwheelBucketAttemptTransition MarkConfirmed(WaterwheelBucketAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, WaterwheelBucketAttemptPhase.Pending, WaterwheelBucketAttemptPhase.Confirmed, -1, "waterwheel-bucket-attempt-not-pending");

    public static WaterwheelBucketAttemptTransition MarkLockedUnknown(WaterwheelBucketAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, WaterwheelBucketAttemptPhase.Pending, WaterwheelBucketAttemptPhase.LockedUnknown, -1, "waterwheel-bucket-attempt-not-pending");

    public static WaterwheelBucketAttemptTransition MarkRejected(WaterwheelBucketAttemptLedger? state, long attemptId, WaterwheelBucketRejectionCategory category)
    {
        if (category is not (WaterwheelBucketRejectionCategory.ServerRejected or WaterwheelBucketRejectionCategory.EvidenceInsufficient or WaterwheelBucketRejectionCategory.BackoffExhausted))
            return WaterwheelBucketAttemptTransition.Rejected("waterwheel-bucket-attempt-rejection-invalid");
        return Transition(state, attemptId, WaterwheelBucketAttemptPhase.Pending, WaterwheelBucketAttemptPhase.Rejected, (int)category, "waterwheel-bucket-attempt-not-pending");
    }

    public static ImmutableArray<long> AttemptedBucketNosForDay(WaterwheelBucketAttemptLedger state, string dayKey)
    {
        var ids = new SortedSet<long>();
        foreach (var entry in state.Entries)
            if (entry.DayKey == dayKey) ids.Add(entry.BucketNo);
        return ids.ToImmutableArray();
    }

    private static int Find(WaterwheelBucketAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }
}
