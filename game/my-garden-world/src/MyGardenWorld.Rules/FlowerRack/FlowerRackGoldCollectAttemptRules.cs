using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerRackGoldCollectAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum FlowerRackGoldCollectRejectionCategory
{
    ServerRejected = 0,
    NoMatureGold = 1,
    SnapshotUnknown = 2,
}

public sealed record FlowerRackGoldCollectAttemptEntry(long AttemptId, string DayKey, string CollectKey, int PlannedMatureGold, long SentUnixMs, FlowerRackGoldCollectAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered flower-rack gold-collect attempt ledger.</summary>
public sealed record FlowerRackGoldCollectAttemptLedger(ImmutableArray<FlowerRackGoldCollectAttemptEntry> Entries)
{
    public static readonly FlowerRackGoldCollectAttemptLedger Empty = new(ImmutableArray<FlowerRackGoldCollectAttemptEntry>.Empty);

    public bool Equals(FlowerRackGoldCollectAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.CollectKey != b.CollectKey
                || a.PlannedMatureGold != b.PlannedMatureGold || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.CollectKey); hash.Add(entry.PlannedMatureGold);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record FlowerRackGoldCollectAttemptTransition(bool Accepted, string Reason, FlowerRackGoldCollectAttemptLedger State);

/// <summary>
/// Pure default-off flower-rack mature-gold collect attempt lifecycle (R-10/R-11). A collect is
/// reserved before any future dispatch decision, then pending until an authoritative outcome is
/// declared. At most one attempt per (dayKey, collectKey): a rejected or unknown-locked collect
/// is never retried the same day; confirmation requires the dual authoritative evidence evaluated
/// by <see cref="FlowerRackGoldReceiptRules"/>. Pure only: no request.
/// </summary>
public static class FlowerRackGoldCollectAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public const int MaxArchivedAttemptsPerMonth = 500;

    /// <summary>Strict canonical <c>yyyy-MM-dd</c> check: exact format and round-trip equality under InvariantCulture.</summary>
    public static bool IsCanonicalDayKey(string? dayKey)
    {
        if (string.IsNullOrEmpty(dayKey) || dayKey.Length != 10) return false;
        return DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && string.Equals(parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), dayKey, StringComparison.Ordinal);
    }

    public static bool TryParseDayKey(string? dayKey, out DateOnly date)
    {
        date = default;
        if (!IsCanonicalDayKey(dayKey)) return false;
        return DateOnly.TryParseExact(dayKey!, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>Canonical <c>yyyy-MM</c> month key for a canonical day key, or null when invalid.</summary>
    public static string? MonthKeyOf(string? dayKey)
    {
        if (!TryParseDayKey(dayKey, out var date)) return null;
        return date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    public static bool IsValid(FlowerRackGoldCollectAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, string)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || !IsCanonicalDayKey(entry.DayKey) || string.IsNullOrWhiteSpace(entry.CollectKey) || entry.PlannedMatureGold <= 0
                || entry.Phase is < FlowerRackGoldCollectAttemptPhase.Reserved or > FlowerRackGoldCollectAttemptPhase.Rejected
                || (entry.Phase == FlowerRackGoldCollectAttemptPhase.Rejected
                    ? entry.Rejection is < (int)FlowerRackGoldCollectRejectionCategory.ServerRejected or > (int)FlowerRackGoldCollectRejectionCategory.SnapshotUnknown
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.CollectKey))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FlowerRackGoldCollectAttemptTransition Reserve(FlowerRackGoldCollectAttemptLedger? state, long attemptId, string dayKey, string collectKey, int plannedMatureGold, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        if (attemptId <= 0 || !IsCanonicalDayKey(dayKey) || string.IsNullOrWhiteSpace(collectKey) || plannedMatureGold <= 0 || sentUnixMs < 0)
            return Rejected(state, "flower-rack-gold-collect-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "flower-rack-gold-collect-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "flower-rack-gold-collect-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.CollectKey == collectKey))
            return Rejected(state, "flower-rack-gold-collect-attempt-collect-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "flower-rack-gold-collect-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, collectKey, plannedMatureGold, sentUnixMs, FlowerRackGoldCollectAttemptPhase.Reserved, NoRejection));
        var next = new FlowerRackGoldCollectAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        return new(true, "flower-rack-gold-collect-attempt-reserved", next);
    }

    public static FlowerRackGoldCollectAttemptTransition MarkPending(FlowerRackGoldCollectAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-gold-collect-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-gold-collect-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackGoldCollectAttemptPhase.Reserved) return Rejected(state, "flower-rack-gold-collect-attempt-not-reserved");
        return new(true, "flower-rack-gold-collect-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackGoldCollectAttemptPhase.Pending }) });
    }

    public static FlowerRackGoldCollectAttemptTransition MarkConfirmed(FlowerRackGoldCollectAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-gold-collect-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-gold-collect-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackGoldCollectAttemptPhase.Pending) return Rejected(state, "flower-rack-gold-collect-attempt-not-pending");
        return new(true, "flower-rack-gold-collect-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackGoldCollectAttemptPhase.Confirmed }) });
    }

    public static FlowerRackGoldCollectAttemptTransition MarkLockedUnknown(FlowerRackGoldCollectAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-gold-collect-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-gold-collect-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackGoldCollectAttemptPhase.Pending) return Rejected(state, "flower-rack-gold-collect-attempt-not-pending");
        return new(true, "flower-rack-gold-collect-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackGoldCollectAttemptPhase.LockedUnknown }) });
    }

    public static FlowerRackGoldCollectAttemptTransition MarkRejected(FlowerRackGoldCollectAttemptLedger? state, long attemptId, FlowerRackGoldCollectRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-gold-collect-attempt-state-invalid");
        if (attemptId <= 0 || category is < FlowerRackGoldCollectRejectionCategory.ServerRejected or > FlowerRackGoldCollectRejectionCategory.SnapshotUnknown)
            return Rejected(state, "flower-rack-gold-collect-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-gold-collect-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackGoldCollectAttemptPhase.Pending) return Rejected(state, "flower-rack-gold-collect-attempt-not-pending");
        return new(true, "flower-rack-gold-collect-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackGoldCollectAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Collect keys attempted on a day, feeding the one-attempt-per-(day, collect) gate.</summary>
    public static IReadOnlyList<string> AttemptedCollectKeysForDay(FlowerRackGoldCollectAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsCanonicalDayKey(dayKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.CollectKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Collect keys locked by an unknown result on a day; never retried that day.</summary>
    public static IReadOnlyList<string> LockedCollectKeysForDay(FlowerRackGoldCollectAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsCanonicalDayKey(dayKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Phase == FlowerRackGoldCollectAttemptPhase.LockedUnknown).Select(e => e.CollectKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Splits a valid live ledger into archivable entries (Confirmed/Rejected with DayKey strictly
    /// before <paramref name="currentDayKey"/>) grouped by month key, and the remaining live entries.</summary>
    public static bool TryPartitionArchivable(FlowerRackGoldCollectAttemptLedger? state, string? currentDayKey,
        out IReadOnlyDictionary<string, IReadOnlyList<FlowerRackGoldCollectAttemptEntry>> byMonth,
        out FlowerRackGoldCollectAttemptLedger remaining)
    {
        byMonth = Array.Empty<KeyValuePair<string, IReadOnlyList<FlowerRackGoldCollectAttemptEntry>>>().ToDictionary(kv => kv.Key, kv => kv.Value);
        remaining = FlowerRackGoldCollectAttemptLedger.Empty;
        if (!IsValid(state) || !TryParseDayKey(currentDayKey, out var current)) return false;
        var grouped = new SortedDictionary<string, List<FlowerRackGoldCollectAttemptEntry>>(StringComparer.Ordinal);
        var kept = ImmutableArray.CreateBuilder<FlowerRackGoldCollectAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if ((entry.Phase == FlowerRackGoldCollectAttemptPhase.Confirmed || entry.Phase == FlowerRackGoldCollectAttemptPhase.Rejected)
                && TryParseDayKey(entry.DayKey, out var entryDate) && entryDate < current)
            {
                var monthKey = MonthKeyOf(entry.DayKey)!;
                if (!grouped.TryGetValue(monthKey, out var list)) grouped[monthKey] = list = new List<FlowerRackGoldCollectAttemptEntry>();
                list.Add(entry);
            }
            else
            {
                kept.Add(entry);
            }
        }
        byMonth = grouped.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<FlowerRackGoldCollectAttemptEntry>)kv.Value, StringComparer.Ordinal);
        remaining = new FlowerRackGoldCollectAttemptLedger(kept.ToImmutable());
        return true;
    }

    /// <summary>Merges archivable entries into a monthly archive shard. Only Confirmed/Rejected entries with
    /// valid rejection state are accepted; duplicate AttemptIds with different content or duplicate
    /// (DayKey, CollectKey) business keys are rejected; exact duplicates already in the shard are skipped.
    /// Result is sorted by AttemptId strictly ascending with unique IDs and capped at
    /// <see cref="MaxArchivedAttemptsPerMonth"/>.</summary>
    public static bool TryMergeArchive(FlowerRackGoldCollectAttemptLedger? existing, IReadOnlyList<FlowerRackGoldCollectAttemptEntry>? incoming,
        out FlowerRackGoldCollectAttemptLedger merged)
    {
        merged = FlowerRackGoldCollectAttemptLedger.Empty;
        if (existing is null || incoming is null || !IsValid(existing)) return false;
        if (existing.Entries.Length > MaxArchivedAttemptsPerMonth) return false;
        var byId = new Dictionary<long, FlowerRackGoldCollectAttemptEntry>();
        var seenBusinessKeys = new HashSet<(string, string)>();
        foreach (var entry in existing.Entries)
        {
            // Archive shards only ever hold terminal entries: a live-valid but non-terminal
            // phase (Reserved/Pending/LockedUnknown) or an invalid rejection in the existing
            // shard must reject the whole merge, not slip in via the live IsValid check above.
            if (entry.Phase != FlowerRackGoldCollectAttemptPhase.Confirmed && entry.Phase != FlowerRackGoldCollectAttemptPhase.Rejected) return false;
            if (entry.Phase == FlowerRackGoldCollectAttemptPhase.Rejected
                ? entry.Rejection is < (int)FlowerRackGoldCollectRejectionCategory.ServerRejected or > (int)FlowerRackGoldCollectRejectionCategory.SnapshotUnknown
                : entry.Rejection != NoRejection) return false;
            if (!byId.TryAdd(entry.AttemptId, entry)) return false;
            if (!seenBusinessKeys.Add((entry.DayKey, entry.CollectKey))) return false;
        }
        foreach (var entry in incoming)
        {
            if (entry is null || entry.AttemptId <= 0 || !IsCanonicalDayKey(entry.DayKey) || string.IsNullOrWhiteSpace(entry.CollectKey)
                || entry.PlannedMatureGold <= 0 || entry.SentUnixMs < 0) return false;
            if (entry.Phase != FlowerRackGoldCollectAttemptPhase.Confirmed && entry.Phase != FlowerRackGoldCollectAttemptPhase.Rejected) return false;
            if (entry.Phase == FlowerRackGoldCollectAttemptPhase.Rejected
                ? entry.Rejection is < (int)FlowerRackGoldCollectRejectionCategory.ServerRejected or > (int)FlowerRackGoldCollectRejectionCategory.SnapshotUnknown
                : entry.Rejection != NoRejection) return false;
            if (byId.TryGetValue(entry.AttemptId, out var prior))
            {
                if (!prior.Equals(entry)) return false;
                continue; // identical entry already archived: idempotent skip
            }
            if (!seenBusinessKeys.Add((entry.DayKey, entry.CollectKey))) return false;
            byId.Add(entry.AttemptId, entry);
        }
        var sorted = byId.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (sorted.Length > MaxArchivedAttemptsPerMonth) return false;
        merged = new FlowerRackGoldCollectAttemptLedger(sorted);
        return IsValid(merged);
    }

    private static int Find(FlowerRackGoldCollectAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static FlowerRackGoldCollectAttemptTransition Rejected(FlowerRackGoldCollectAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : FlowerRackGoldCollectAttemptLedger.Empty);
}
