using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

/// <summary>
/// Local coordinator for durable waterwheel bucket failure backoff. It persists only the states the pure
/// <see cref="WaterwheelBucketFailureRules.Record"/> transition produces and never classifies a receive result
/// or dispatches a receive. Invalid stored state or IO failures report Unavailable without writing.
/// </summary>
public static class WaterwheelBucketFailureCoordinator
{
    public enum CoordinatorOutcome
    {
        Recorded = 0,
        Unavailable = 1,
    }

    public static CoordinatorOutcome RecordFailure(IWaterwheelBucketFailureStore store, long bucketNo, long nowUnixMs, TimeZoneInfo timeZone)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        ArgumentNullException.ThrowIfNull(timeZone);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == WaterwheelBucketFailureFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var entries = read.Status == WaterwheelBucketFailureFileStatus.Valid ? read.Entries : ImmutableArray<WaterwheelBucketFailureState>.Empty;
        WaterwheelBucketFailureState? previous = null;
        foreach (var entry in entries) if (entry.BucketNo == bucketNo) previous = entry;
        var recording = WaterwheelBucketFailureRules.Record(previous, bucketNo, nowUnixMs, timeZone);
        if (!recording.Recorded || recording.State is null) return CoordinatorOutcome.Unavailable;
        var next = new List<WaterwheelBucketFailureState>();
        var replaced = false;
        foreach (var entry in entries)
        {
            if (entry.BucketNo == bucketNo && entry.DayKey == recording.State.DayKey)
            { next.Add(recording.State); replaced = true; }
            else { next.Add(entry); }
        }
        if (!replaced) next.Add(recording.State);
        var nextArray = next.ToImmutableArray();
        try { store.Write(nextArray); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == WaterwheelBucketFailureFileStatus.Valid && verify.Entries.SequenceEqual(nextArray)
            ? CoordinatorOutcome.Recorded
            : CoordinatorOutcome.Unavailable;
    }

    /// <summary>Three-state gate: only an explicit <see cref="PendingGate.NotPending"/> may allow a receive;
    /// a missing store, a busy lease or a non-valid read is <see cref="PendingGate.Unavailable"/>, never
    /// silently treated as "no backoff".</summary>
    public enum PendingGate
    {
        Pending = 0,
        NotPending = 1,
        Unavailable = 2,
    }

    public static PendingGate CheckPending(IWaterwheelBucketFailureStore store, long bucketNo, long nowUnixMs, TimeZoneInfo timeZone)
    {
        if (store is null) return PendingGate.Unavailable;
        ArgumentNullException.ThrowIfNull(timeZone);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return PendingGate.Unavailable;
        var read = store.Read();
        if (read.Status != WaterwheelBucketFailureFileStatus.Valid) return PendingGate.Unavailable;
        foreach (var entry in read.Entries)
            if (entry.BucketNo == bucketNo && WaterwheelBucketFailureRules.IsPending(entry, bucketNo, nowUnixMs, timeZone)) return PendingGate.Pending;
        return PendingGate.NotPending;
    }
}
