using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.GardenLand;

public enum GardenLandActionKind
{
    Water = 0,
    Plant = 1,
    SpeedUpFree = 2,
}

public enum GardenLandActionAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum GardenLandActionRejectionCategory
{
    ServerRejected = 0,
    InsufficientWater = 1,
    SeedUnavailable = 2,
    ThresholdNotMet = 3,
}

public sealed record GardenLandActionAttemptEntry(long AttemptId, string DayKey, GardenLandActionKind Action, long LandId, long FlowerId, long SentUnixMs, GardenLandActionAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered garden-land action attempt ledger.</summary>
public sealed record GardenLandActionAttemptLedger(ImmutableArray<GardenLandActionAttemptEntry> Entries)
{
    public static readonly GardenLandActionAttemptLedger Empty = new(ImmutableArray<GardenLandActionAttemptEntry>.Empty);

    public bool Equals(GardenLandActionAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.Action != b.Action
                || a.LandId != b.LandId || a.FlowerId != b.FlowerId || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.Action); hash.Add(entry.LandId);
                hash.Add(entry.FlowerId); hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record GardenLandActionAttemptTransition(bool Accepted, string Reason, GardenLandActionAttemptLedger State);

/// <summary>
/// Pure default-off garden-land water/plant/free-speedup attempt lifecycle (L-09/L-11/L-12/L-16).
/// An action is reserved before any future dispatch decision, then pending until authoritative land-state
/// evidence is declared. At most one attempt per (dayKey, action, landId): a rejected or unknown-locked
/// land/action is never retried the same day; plant attempts record the flower id, water and free-speedup
/// attempts record flower id 0. Confirmation requires authoritative evidence declared by the caller.
/// Pure only: no request.
/// </summary>
public static class GardenLandActionAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;
    public const int MaxArchivedAttemptsPerMonth = 500;

    public static bool IsValidDayKey(string? dayKey)
    {
        if (string.IsNullOrWhiteSpace(dayKey) || dayKey.Length != 10) return false;
        return DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == dayKey;
    }

    public static bool IsValidMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || monthKey.Length != 7) return false;
        return DateOnly.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }

    public static bool IsValid(GardenLandActionAttemptLedger? state)
        => IsValid(state, MaxKeptAttempts);

    public static bool IsValid(GardenLandActionAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, GardenLandActionKind, long)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || !IsValidDayKey(entry.DayKey) || entry.LandId <= 0 || entry.FlowerId < 0
                || entry.Action is < GardenLandActionKind.Water or > GardenLandActionKind.SpeedUpFree
                || (entry.Action == GardenLandActionKind.Plant ? entry.FlowerId <= 0 : entry.FlowerId != 0)
                || entry.Phase is < GardenLandActionAttemptPhase.Reserved or > GardenLandActionAttemptPhase.Rejected
                || (entry.Phase == GardenLandActionAttemptPhase.Rejected
                    ? entry.Rejection is < (int)GardenLandActionRejectionCategory.ServerRejected or > (int)GardenLandActionRejectionCategory.ThresholdNotMet
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.Action, entry.LandId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static GardenLandActionAttemptTransition Reserve(GardenLandActionAttemptLedger? state, long attemptId, string dayKey, GardenLandActionKind action, long landId, long flowerId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        if (attemptId <= 0 || !IsValidDayKey(dayKey) || landId <= 0 || sentUnixMs < 0
            || action is < GardenLandActionKind.Water or > GardenLandActionKind.SpeedUpFree
            || (action == GardenLandActionKind.Plant ? flowerId <= 0 : flowerId != 0))
            return Rejected(state, "garden-land-action-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "garden-land-action-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "garden-land-action-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.Action == action && e.LandId == landId))
            return Rejected(state, "garden-land-action-attempt-land-action-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "garden-land-action-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, action, landId, flowerId, sentUnixMs, GardenLandActionAttemptPhase.Reserved, NoRejection));
        var next = new GardenLandActionAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        return new(true, "garden-land-action-attempt-reserved", next);
    }

    public static GardenLandActionAttemptTransition MarkPending(GardenLandActionAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-action-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-action-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandActionAttemptPhase.Reserved) return Rejected(state, "garden-land-action-attempt-not-reserved");
        return new(true, "garden-land-action-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandActionAttemptPhase.Pending }) });
    }

    public static GardenLandActionAttemptTransition MarkConfirmed(GardenLandActionAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-action-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-action-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandActionAttemptPhase.Pending) return Rejected(state, "garden-land-action-attempt-not-pending");
        return new(true, "garden-land-action-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandActionAttemptPhase.Confirmed }) });
    }

    public static GardenLandActionAttemptTransition MarkLockedUnknown(GardenLandActionAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "garden-land-action-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-action-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandActionAttemptPhase.Pending) return Rejected(state, "garden-land-action-attempt-not-pending");
        return new(true, "garden-land-action-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandActionAttemptPhase.LockedUnknown }) });
    }

    public static GardenLandActionAttemptTransition MarkRejected(GardenLandActionAttemptLedger? state, long attemptId, GardenLandActionRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "garden-land-action-attempt-state-invalid");
        if (attemptId <= 0 || category is < GardenLandActionRejectionCategory.ServerRejected or > GardenLandActionRejectionCategory.ThresholdNotMet)
            return Rejected(state, "garden-land-action-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "garden-land-action-attempt-not-found");
        if (state!.Entries[i].Phase != GardenLandActionAttemptPhase.Pending) return Rejected(state, "garden-land-action-attempt-not-pending");
        return new(true, "garden-land-action-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = GardenLandActionAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Land ids attempted for an action on a day, feeding the one-attempt-per-(day, action, land) gate.</summary>
    public static IReadOnlyList<long> AttemptedLandIdsForDay(GardenLandActionAttemptLedger? state, string dayKey, GardenLandActionKind action)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey) || action is < GardenLandActionKind.Water or > GardenLandActionKind.SpeedUpFree) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Action == action).Select(e => e.LandId).Distinct().OrderBy(id => id).ToArray();
    }

    public static bool TryPartition(GardenLandActionAttemptLedger? state, string? currentDayKey, out GardenLandActionAttemptLedger? kept, out GardenLandActionAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is GardenLandActionAttemptPhase.Confirmed or GardenLandActionAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new GardenLandActionAttemptLedger(keptEntries.ToImmutable());
        archivable = new GardenLandActionAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(GardenLandActionAttemptLedger? archive, IReadOnlyList<GardenLandActionAttemptEntry>? incoming, out GardenLandActionAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(GardenLandActionAttemptLedger? archive, IReadOnlyList<GardenLandActionAttemptEntry>? incoming, int maxEntries, out GardenLandActionAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (GardenLandActionAttemptPhase.Confirmed or GardenLandActionAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, GardenLandActionKind, long), GardenLandActionAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byKey[(entry.DayKey, entry.Action, entry.LandId)] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.LandId < 1
                || entry.SentUnixMs < 0 || entry.Action is < GardenLandActionKind.Water or > GardenLandActionKind.SpeedUpFree
                || (entry.Action == GardenLandActionKind.Plant ? entry.FlowerId <= 0 : entry.FlowerId != 0)
                || entry.Phase is not (GardenLandActionAttemptPhase.Confirmed or GardenLandActionAttemptPhase.Rejected)) return false;
            if (entry.Phase == GardenLandActionAttemptPhase.Rejected)
            {
                if (entry.Rejection is < (int)GardenLandActionRejectionCategory.ServerRejected or > (int)GardenLandActionRejectionCategory.ThresholdNotMet) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.Action, entry.LandId), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.Action, entry.LandId)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new GardenLandActionAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }
    private static int Find(GardenLandActionAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static GardenLandActionAttemptTransition Rejected(GardenLandActionAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : GardenLandActionAttemptLedger.Empty);
}
