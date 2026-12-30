using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.ActivityRewards;

public sealed record YzCallAttemptKey(long BatchId, DateOnly Period);

public enum YzCallAttemptPhase
{
    Reserved = 0,
    Attempted = 1,
}

public sealed record YzCallAttemptEntry(long AttemptId, YzCallAttemptKey Key, YzCallAttemptPhase Phase);

/// <summary>Content equality for the immutable ordered YzCall attempt ledger; arrays are never compared by reference.</summary>
public sealed record YzCallAttemptLedger(ImmutableArray<YzCallAttemptEntry> Entries)
{
    public static readonly YzCallAttemptLedger Empty = new(ImmutableArray<YzCallAttemptEntry>.Empty);

    public bool Equals(YzCallAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.Phase != b.Phase || !Equals(a.Key, b.Key)) return false;
        }
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        if (!Entries.IsDefault)
        {
            foreach (var entry in Entries)
            {
                if (entry is null) continue;
                hash.Add(entry.AttemptId); hash.Add(entry.Phase); hash.Add(entry.Key);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record YzCallAttemptTransition(bool Accepted, string Reason, YzCallAttemptLedger State);

/// <summary>
/// Pure default-off durable intent lifecycle for the YzCall daily free claim. A (batch, period) key is recorded
/// at most once forever, so a restart cannot re-plan a claim. Reservation only records local intent before any
/// dispatch; no request is sent, observed or executed here, and no receipt or reward is confirmed.
/// </summary>
public static class YzCallAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int MaxArchivedAttemptsPerMonth = 500;

    public static bool IsValid(YzCallAttemptLedger? state)
        => IsValid(state, MaxKeptAttempts);

    /// <summary>Validates a ledger against an explicit entry cap: the live ledger uses
    /// <see cref="MaxKeptAttempts"/>, monthly archive shards use <see cref="MaxArchivedAttemptsPerMonth"/>.</summary>
    public static bool IsValid(YzCallAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0; var keys = new HashSet<YzCallAttemptKey>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.Key is null || !IsValidKey(entry.Key)
                || entry.Phase is < YzCallAttemptPhase.Reserved or > YzCallAttemptPhase.Attempted) return false;
            if (!keys.Add(entry.Key)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static bool IsValidMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || monthKey.Length != 7) return false;
        return DateTime.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }

    /// <summary>
    /// Splits a live ledger into entries kept live and entries archivable as of an explicit
    /// <paramref name="currentDay"/>: only Attempted entries whose Period is strictly before
    /// <paramref name="currentDay"/> are archivable. Reserved entries, same-day and future
    /// entries always stay live. Attempted is terminal but its outcome is unknown, so archived
    /// entries keep phase Attempted and are never re-labelled as confirmed or successful.
    /// </summary>
    public static bool TryPartition(YzCallAttemptLedger? state, DateOnly currentDay, out YzCallAttemptLedger? kept, out YzCallAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<YzCallAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<YzCallAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (entry.Phase == YzCallAttemptPhase.Attempted && entry.Key.Period < currentDay)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new YzCallAttemptLedger(keptEntries.ToImmutable());
        archivable = new YzCallAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(YzCallAttemptLedger? archive, IReadOnlyList<YzCallAttemptEntry>? incoming, out YzCallAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    /// <summary>
    /// Merges incoming Attempted entries into one monthly archive shard. The shard and the
    /// result hold Attempted entries only (Reserved never archives), AttemptIds are globally
    /// unique and strictly increasing after sorting, (BatchId, Period) keys are unique, and a
    /// completely identical entry (same AttemptId, key and phase) is an idempotent retry that
    /// is skipped. Any conflict, duplicate key, non-Attempted entry or overflow of
    /// <paramref name="maxEntries"/> is rejected without producing a merged ledger.
    /// </summary>
    public static bool TryMergeArchive(YzCallAttemptLedger? archive, IReadOnlyList<YzCallAttemptEntry>? incoming, int maxEntries, out YzCallAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        var byAttemptId = new Dictionary<long, YzCallAttemptEntry>();
        var keys = new HashSet<YzCallAttemptKey>();
        foreach (var entry in archive!.Entries)
        {
            if (entry.Phase != YzCallAttemptPhase.Attempted) return false;
            if (!byAttemptId.TryAdd(entry.AttemptId, entry) || !keys.Add(entry.Key)) return false;
        }
        foreach (var entry in incoming)
        {
            if (entry is null || entry.AttemptId < 1 || !IsValidKey(entry.Key) || entry.Phase != YzCallAttemptPhase.Attempted) return false;
            if (byAttemptId.TryGetValue(entry.AttemptId, out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!keys.Add(entry.Key)) return false;
            byAttemptId.Add(entry.AttemptId, entry);
        }
        if (byAttemptId.Count > maxEntries) return false;
        var entries = byAttemptId.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        var candidate = new YzCallAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static bool IsValidKey(YzCallAttemptKey? key) => key is not null && key.BatchId > 0;

    public static YzCallAttemptTransition Reserve(YzCallAttemptLedger? state, long attemptId, YzCallAttemptKey? key)
    {
        if (!IsValid(state)) return Rejected(state, "yzcall-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "yzcall-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "yzcall-attempt-id-invalid");
        if (!IsValidKey(key)) return Rejected(state, "yzcall-attempt-key-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "yzcall-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "yzcall-attempt-id-not-increasing");
        if (state.Entries.Any(e => Equals(e.Key, key))) return Rejected(state, "yzcall-attempt-target-already-recorded");
        var next = state with { Entries = state.Entries.Add(new(attemptId, key!, YzCallAttemptPhase.Reserved)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "yzcall-attempt-state-invalid");
        return new(true, "yzcall-attempt-reserved", next);
    }

    public static YzCallAttemptTransition MarkAttempted(YzCallAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "yzcall-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "yzcall-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "yzcall-attempt-not-found");
        if (state!.Entries[i].Phase != YzCallAttemptPhase.Reserved) return Rejected(state, "yzcall-attempt-not-reserved");
        return new(true, "yzcall-attempt-marked-attempted", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = YzCallAttemptPhase.Attempted }) });
    }

    /// <summary>Maps a ledger to the planner's attempt lookup; invalid or missing state is never fresh.</summary>
    public static YzCallAttemptState Lookup(YzCallAttemptLedger? state, long batchId, DateOnly period)
    {
        if (!IsValid(state) || batchId <= 0) return YzCallAttemptState.Unknown;
        foreach (var entry in state!.Entries)
        {
            if (entry.Key.BatchId == batchId && entry.Key.Period.Equals(period))
                return YzCallAttemptState.Attempted;
        }
        return YzCallAttemptState.NotAttempted;
    }

    private static int Find(YzCallAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static YzCallAttemptTransition Rejected(YzCallAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : YzCallAttemptLedger.Empty);
}
