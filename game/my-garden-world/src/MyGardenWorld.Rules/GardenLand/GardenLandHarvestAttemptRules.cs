using System.Globalization;
using System.Collections.Immutable;

namespace MyGardenWorld.Rules.GardenLand;

public enum GardenLandHarvestAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum GardenLandHarvestRejectionCategory
{
    ServerRejected = 0,
    LandNotMature = 1,
    GuardBlocked = 2,
}

public sealed record GardenLandHarvestAttemptEntry(long AttemptId, string DayKey, long LandId, long SentUnixMs, GardenLandHarvestAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered garden-land harvest attempt ledger.</summary>
public sealed record GardenLandHarvestAttemptLedger(ImmutableArray<GardenLandHarvestAttemptEntry> Entries)
{
    public static readonly GardenLandHarvestAttemptLedger Empty = new(ImmutableArray<GardenLandHarvestAttemptEntry>.Empty);

    public bool Equals(GardenLandHarvestAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.LandId != b.LandId
                || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.LandId);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record GardenLandHarvestAttemptTransition(bool Accepted, string Reason, GardenLandHarvestAttemptLedger State);

/// <summary>
/// Pure default-off garden-land harvest attempt lifecycle (L-05/L-07/L-22). A harvest is reserved before any
/// future dispatch decision, then pending until an authoritative land-state change is declared. At most one
/// attempt per (dayKey, landId): a rejected or unknown-locked land is never re-harvested the same day;
/// confirmation requires authoritative evidence declared by the caller. Pure only: no request.
/// </summary>
public static class GardenLandHarvestAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;
    public const int MaxArchivedAttemptsPerMonth = 500;

    public static bool IsValidDayKey(string? dayKey)
    {
        if (string.IsNullOrWhiteSpace(dayKey) || dayKey.Length != 10) return false;
        return DateTime.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == dayKey;
    }

    public static bool IsValidMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || monthKey.Length != 7) return false;
        return DateTime.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }

    public static bool IsValid(GardenLandHarvestAttemptLedger? state) => IsValid(state, MaxKeptAttempts);

    public static bool IsValid(GardenLandHarvestAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || !IsValidDayKey(entry.DayKey) || entry.LandId <= 0
                || entry.Phase is < GardenLandHarvestAttemptPhase.Reserved or > GardenLandHarvestAttemptPhase.Rejected
                || (entry.Phase == GardenLandHarvestAttemptPhase.Rejected
                    ? entry.Rejection is < (int)GardenLandHarvestRejectionCategory.ServerRejected or > (int)GardenLandHarvestRejectionCategory.GuardBlocked
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.LandId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static GardenLandHarvestAttemptTransition Reserve(GardenLandHarvestAttemptLedger? state, long attemptId, string dayKey, long landId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        if (attemptId <= 0 || !IsValidDayKey(dayKey) || landId <= 0 || sentUnixMs < 0)
            return Rejected(state, "garden-land-harvest-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "garden-land-harvest-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "garden-land-harvest-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.LandId == landId))
            return Rejected(state, "garden-land-harvest-attempt-land-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "garden-land-harvest-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, landId, sentUnixMs, GardenLandHarvestAttemptPhase.Reserved, NoRejection));
        var next = new GardenLandHarvestAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        return new(true, "garden-land-harvest-attempt-reserved", next);
    }

    public static GardenLandHarvestAttemptTransition MarkPending(GardenLandHarvestAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-harvest-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-harvest-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandHarvestAttemptPhase.Reserved) return Rejected(state, "garden-land-harvest-attempt-not-reserved");
        return new(true, "garden-land-harvest-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandHarvestAttemptPhase.Pending }) });
    }

    public static GardenLandHarvestAttemptTransition MarkConfirmed(GardenLandHarvestAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-harvest-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-harvest-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandHarvestAttemptPhase.Pending) return Rejected(state, "garden-land-harvest-attempt-not-pending");
        return new(true, "garden-land-harvest-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandHarvestAttemptPhase.Confirmed }) });
    }

    public static GardenLandHarvestAttemptTransition MarkLockedUnknown(GardenLandHarvestAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-harvest-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-harvest-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandHarvestAttemptPhase.Pending) return Rejected(state, "garden-land-harvest-attempt-not-pending");
        return new(true, "garden-land-harvest-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandHarvestAttemptPhase.LockedUnknown }) });
    }

    public static GardenLandHarvestAttemptTransition MarkRejected(GardenLandHarvestAttemptLedger? state, long attemptId, GardenLandHarvestRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-harvest-attempt-state-invalid");
        if (attemptId <= 0 || category is < GardenLandHarvestRejectionCategory.ServerRejected or > GardenLandHarvestRejectionCategory.GuardBlocked)
            return Rejected(state, "garden-land-harvest-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-harvest-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandHarvestAttemptPhase.Pending) return Rejected(state, "garden-land-harvest-attempt-not-pending");
        return new(true, "garden-land-harvest-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandHarvestAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Land ids attempted on a day, feeding the one-attempt-per-(day, land) gate.</summary>
    public static IReadOnlyList<long> AttemptedLandIdsForDay(GardenLandHarvestAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.LandId).Distinct().OrderBy(id => id).ToArray();
    }

    /// <summary>Land ids locked by an unknown result on a day; never re-harvested that day.</summary>
    public static IReadOnlyList<long> LockedLandIdsForDay(GardenLandHarvestAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Phase == GardenLandHarvestAttemptPhase.LockedUnknown).Select(e => e.LandId).Distinct().OrderBy(id => id).ToArray();
    }

    public static bool TryPartition(GardenLandHarvestAttemptLedger? state, string? currentDayKey, out GardenLandHarvestAttemptLedger? kept, out GardenLandHarvestAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<GardenLandHarvestAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<GardenLandHarvestAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is GardenLandHarvestAttemptPhase.Confirmed or GardenLandHarvestAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new GardenLandHarvestAttemptLedger(keptEntries.ToImmutable());
        archivable = new GardenLandHarvestAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(GardenLandHarvestAttemptLedger? archive, IReadOnlyList<GardenLandHarvestAttemptEntry>? incoming, out GardenLandHarvestAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(GardenLandHarvestAttemptLedger? archive, IReadOnlyList<GardenLandHarvestAttemptEntry>? incoming, int maxEntries, out GardenLandHarvestAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (GardenLandHarvestAttemptPhase.Confirmed or GardenLandHarvestAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, long), GardenLandHarvestAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byKey[(entry.DayKey, entry.LandId)] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.LandId < 1
                || entry.SentUnixMs < 0 || entry.Phase is not (GardenLandHarvestAttemptPhase.Confirmed or GardenLandHarvestAttemptPhase.Rejected)) return false;
            if (entry.Phase == GardenLandHarvestAttemptPhase.Rejected)
            {
                if (entry.Rejection is < (int)GardenLandHarvestRejectionCategory.ServerRejected or > (int)GardenLandHarvestRejectionCategory.GuardBlocked) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.LandId), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.LandId)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new GardenLandHarvestAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static int Find(GardenLandHarvestAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static GardenLandHarvestAttemptTransition Rejected(GardenLandHarvestAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : GardenLandHarvestAttemptLedger.Empty);
}
