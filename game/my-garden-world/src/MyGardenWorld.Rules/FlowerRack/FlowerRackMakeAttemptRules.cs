using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerRackMakeAttemptPhase { Reserved = 0, Pending = 1, Confirmed = 2, LockedUnknown = 3, Rejected = 4 }
public enum FlowerRackMakeRejectionCategory { ServerRejected = 0, NoMaterial = 1, TargetNotAllowed = 2 }

public sealed record FlowerRackMakeAttemptEntry(long AttemptId, string DayKey, long ArtId, long SentUnixMs, FlowerRackMakeAttemptPhase Phase, int Rejection);
public sealed record FlowerRackMakeAttemptLedger(ImmutableArray<FlowerRackMakeAttemptEntry> Entries)
{
    public static FlowerRackMakeAttemptLedger Empty => new(ImmutableArray<FlowerRackMakeAttemptEntry>.Empty);
};
public sealed record FlowerRackMakeAttemptTransition(bool Accepted, string Reason, FlowerRackMakeAttemptLedger? State);

public static class FlowerRackMakeAttemptRules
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

    public static bool IsValid(FlowerRackMakeAttemptLedger? state) => IsValid(state, MaxKeptAttempts);

    public static bool IsValid(FlowerRackMakeAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || !IsValidDayKey(entry.DayKey) || entry.ArtId <= 0
                || entry.Phase is < FlowerRackMakeAttemptPhase.Reserved or > FlowerRackMakeAttemptPhase.Rejected
                || (entry.Phase == FlowerRackMakeAttemptPhase.Rejected
                    ? entry.Rejection is < (int)FlowerRackMakeRejectionCategory.ServerRejected or > (int)FlowerRackMakeRejectionCategory.TargetNotAllowed
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.ArtId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FlowerRackMakeAttemptTransition Reserve(FlowerRackMakeAttemptLedger? state, long attemptId, string dayKey, long artId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0 || !IsValidDayKey(dayKey) || artId <= 0 || sentUnixMs < 0)
            return Rejected(state, "flower-rack-make-attempt-input-invalid");
        var entries = state!.Entries;
        if (entries.Length >= MaxKeptAttempts)
            return Rejected(state, "flower-rack-make-attempt-ledger-full");
        if (entries.Any(e => e.AttemptId == attemptId))
            return Rejected(state, "flower-rack-make-attempt-duplicate-attempt-id");
        if (entries.Any(e => e.AttemptId > attemptId))
            return Rejected(state, "flower-rack-make-attempt-id-not-increasing");
        if (entries.Any(e => e.DayKey == dayKey && e.ArtId == artId))
            return Rejected(state, "flower-rack-make-attempt-art-day-already-attempted");
        var next = new FlowerRackMakeAttemptEntry(attemptId, dayKey, artId, sentUnixMs, FlowerRackMakeAttemptPhase.Reserved, NoRejection);
        var updated = new FlowerRackMakeAttemptLedger(entries.Add(next));
        return IsValid(updated)
            ? new(true, string.Empty, updated)
            : Rejected(state, "flower-rack-make-attempt-result-invalid");
    }

    public static FlowerRackMakeAttemptTransition MarkPending(FlowerRackMakeAttemptLedger? state, long attemptId)
        => Transition(state, attemptId, FlowerRackMakeAttemptPhase.Reserved, FlowerRackMakeAttemptPhase.Pending, NoRejection, "flower-rack-make-attempt-not-reserved");

    public static FlowerRackMakeAttemptTransition MarkConfirmed(FlowerRackMakeAttemptLedger? state, long attemptId)
        => Transition(state, attemptId, FlowerRackMakeAttemptPhase.Pending, FlowerRackMakeAttemptPhase.Confirmed, NoRejection, "flower-rack-make-attempt-not-pending");

    public static FlowerRackMakeAttemptTransition MarkLockedUnknown(FlowerRackMakeAttemptLedger? state, long attemptId)
        => Transition(state, attemptId, FlowerRackMakeAttemptPhase.Pending, FlowerRackMakeAttemptPhase.LockedUnknown, NoRejection, "flower-rack-make-attempt-not-pending");

    public static FlowerRackMakeAttemptTransition MarkRejected(FlowerRackMakeAttemptLedger? state, long attemptId, FlowerRackMakeRejectionCategory category)
    {
        if (state is null || !IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (category is < FlowerRackMakeRejectionCategory.ServerRejected or > FlowerRackMakeRejectionCategory.TargetNotAllowed)
            return Rejected(state, "flower-rack-make-attempt-rejection-invalid");
        return Transition(state, attemptId, FlowerRackMakeAttemptPhase.Pending, FlowerRackMakeAttemptPhase.Rejected, (int)category, "flower-rack-make-attempt-not-pending");
    }

    public static IReadOnlyList<long> AttemptedArtIdsForDay(FlowerRackMakeAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.ArtId).Distinct().OrderBy(id => id).ToArray();
    }

    public static bool TryPartition(FlowerRackMakeAttemptLedger? state, string? currentDayKey, out FlowerRackMakeAttemptLedger? kept, out FlowerRackMakeAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<FlowerRackMakeAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<FlowerRackMakeAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is FlowerRackMakeAttemptPhase.Confirmed or FlowerRackMakeAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new FlowerRackMakeAttemptLedger(keptEntries.ToImmutable());
        archivable = new FlowerRackMakeAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(FlowerRackMakeAttemptLedger? archive, IReadOnlyList<FlowerRackMakeAttemptEntry>? incoming, out FlowerRackMakeAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(FlowerRackMakeAttemptLedger? archive, IReadOnlyList<FlowerRackMakeAttemptEntry>? incoming, int maxEntries, out FlowerRackMakeAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (FlowerRackMakeAttemptPhase.Confirmed or FlowerRackMakeAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, long), FlowerRackMakeAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byKey[(entry.DayKey, entry.ArtId)] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.ArtId < 1
                || entry.SentUnixMs < 0 || entry.Phase is not (FlowerRackMakeAttemptPhase.Confirmed or FlowerRackMakeAttemptPhase.Rejected)) return false;
            if (entry.Phase == FlowerRackMakeAttemptPhase.Rejected)
            {
                if (entry.Rejection is < (int)FlowerRackMakeRejectionCategory.ServerRejected or > (int)FlowerRackMakeRejectionCategory.TargetNotAllowed) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.ArtId), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.ArtId)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new FlowerRackMakeAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static int Find(FlowerRackMakeAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static FlowerRackMakeAttemptTransition Transition(FlowerRackMakeAttemptLedger? state, long attemptId, FlowerRackMakeAttemptPhase requiredPhase, FlowerRackMakeAttemptPhase nextPhase, int rejection, string notFoundReason)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        var valid = state!;
        var index = Find(valid, attemptId);
        if (index < 0 || valid.Entries[index].Phase != requiredPhase) return Rejected(state, notFoundReason);
        var updatedEntries = valid.Entries.SetItem(index, valid.Entries[index] with { Phase = nextPhase, Rejection = rejection });
        var updated = new FlowerRackMakeAttemptLedger(updatedEntries);
        return IsValid(updated)
            ? new(true, string.Empty, updated)
            : Rejected(state, "flower-rack-make-attempt-result-invalid");
    }

    private static FlowerRackMakeAttemptTransition Rejected(FlowerRackMakeAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : FlowerRackMakeAttemptLedger.Empty);
}
