using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.Pearl;

public enum PearlDailyFreeAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum PearlDailyFreeRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    AlreadyReceived = 2
}

public sealed record PearlDailyFreeAttemptEntry(
    long AttemptId,
    string DayKey,
    long SentUnixMs,
    PearlDailyFreeAttemptPhase Phase,
    int Rejection);

public sealed record PearlDailyFreeAttemptLedger(ImmutableArray<PearlDailyFreeAttemptEntry> Entries)
{
    public static PearlDailyFreeAttemptLedger Empty => new(ImmutableArray<PearlDailyFreeAttemptEntry>.Empty);
}

public readonly record struct PearlDailyFreeAttemptTransition(
    bool Accepted,
    PearlDailyFreeAttemptLedger? State,
    string Reason)
{
    public static PearlDailyFreeAttemptTransition AcceptedState(PearlDailyFreeAttemptLedger state) => new(true, state, "");
    public static PearlDailyFreeAttemptTransition Rejected(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure default-off pearl daily-free claim attempt lifecycle (PL-09). At most one attempt per local day:
/// a reservation records local intent before any dispatch decision; confirmation requires an explicit
/// caller declaration of authoritative ledger-day evidence. The ledger is bounded: a full ledger fails
/// closed instead of dropping Pending/LockedUnknown/Rejected locks. No request is sent here.
/// </summary>
public static class PearlDailyFreeAttemptRules
{
    public const int MaxKeptAttempts = 500;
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
        return DateTime.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }

    public static bool IsValid(PearlDailyFreeAttemptLedger? state) => IsValid(state, MaxKeptAttempts);

    public static bool IsValid(PearlDailyFreeAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0; var days = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0
                || !IsValidDayKey(entry.DayKey) || entry.SentUnixMs < 0
                || entry.Phase is < PearlDailyFreeAttemptPhase.Reserved or > PearlDailyFreeAttemptPhase.Rejected
                || (entry.Phase == PearlDailyFreeAttemptPhase.Rejected
                    ? entry.Rejection is < 0 or > (int)PearlDailyFreeRejectionCategory.AlreadyReceived
                    : entry.Rejection != -1)
                || !days.Add(entry.DayKey)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static PearlDailyFreeAttemptTransition Reserve(PearlDailyFreeAttemptLedger? state, long attemptId, string dayKey, long sentUnixMs)
    {
        if (!IsValid(state) || attemptId <= 0 || !IsValidDayKey(dayKey) || sentUnixMs < 0)
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-invalid-input");
        var valid = state!;
        if (FindById(valid, attemptId) >= 0)
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-attempt-id-already-recorded");
        if (valid.Entries.Length > 0 && attemptId <= valid.Entries[^1].AttemptId)
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-id-not-increasing");
        if (valid.Entries.Any(e => string.Equals(e.DayKey, dayKey, StringComparison.Ordinal)))
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-day-already-attempted");
        if (valid.Entries.Length >= MaxKeptAttempts)
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-ledger-full");
        var entry = new PearlDailyFreeAttemptEntry(attemptId, dayKey, sentUnixMs, PearlDailyFreeAttemptPhase.Reserved, -1);
        var next = new PearlDailyFreeAttemptLedger(valid.Entries.Add(entry));
        if (!IsValid(next)) return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-invalid-input");
        return PearlDailyFreeAttemptTransition.AcceptedState(next);
    }

    public static PearlDailyFreeAttemptTransition MarkPending(PearlDailyFreeAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, PearlDailyFreeAttemptPhase.Reserved, PearlDailyFreeAttemptPhase.Pending, -1,
            "pearl-daily-free-attempt-not-reserved", entry => entry with { Phase = PearlDailyFreeAttemptPhase.Pending });

    public static PearlDailyFreeAttemptTransition MarkConfirmed(PearlDailyFreeAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, PearlDailyFreeAttemptPhase.Pending, PearlDailyFreeAttemptPhase.Confirmed, -1,
            "pearl-daily-free-attempt-not-pending", entry => entry with { Phase = PearlDailyFreeAttemptPhase.Confirmed });

    public static PearlDailyFreeAttemptTransition MarkLockedUnknown(PearlDailyFreeAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, PearlDailyFreeAttemptPhase.Pending, PearlDailyFreeAttemptPhase.LockedUnknown, -1,
            "pearl-daily-free-attempt-not-pending", entry => entry with { Phase = PearlDailyFreeAttemptPhase.LockedUnknown });

    public static PearlDailyFreeAttemptTransition MarkRejected(PearlDailyFreeAttemptLedger? state, long attemptId, PearlDailyFreeRejectionCategory category)
    {
        if (!Enum.IsDefined(category))
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-rejection-category-invalid");
        return Transition(state, attemptId, PearlDailyFreeAttemptPhase.Pending, PearlDailyFreeAttemptPhase.Rejected, (int)category,
            "pearl-daily-free-attempt-not-pending", entry => entry with { Phase = PearlDailyFreeAttemptPhase.Rejected, Rejection = (int)category });
    }

    private static PearlDailyFreeAttemptTransition Transition(PearlDailyFreeAttemptLedger? state, long attemptId,
        PearlDailyFreeAttemptPhase from, PearlDailyFreeAttemptPhase to, int rejection, string notFromReason,
        Func<PearlDailyFreeAttemptEntry, PearlDailyFreeAttemptEntry> update)
    {
        if (!IsValid(state) || attemptId <= 0)
            return PearlDailyFreeAttemptTransition.Rejected("pearl-daily-free-attempt-invalid-input");
        var valid = state!;
        var index = FindById(valid, attemptId);
        if (index < 0 || valid.Entries[index].Phase != from)
            return PearlDailyFreeAttemptTransition.Rejected(notFromReason);
        var entries = valid.Entries.SetItem(index, update(valid.Entries[index]));
        return PearlDailyFreeAttemptTransition.AcceptedState(new PearlDailyFreeAttemptLedger(entries));
    }

    private static int FindById(PearlDailyFreeAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    public static bool TryPartition(PearlDailyFreeAttemptLedger? state, string? currentDayKey, out PearlDailyFreeAttemptLedger? kept, out PearlDailyFreeAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is PearlDailyFreeAttemptPhase.Confirmed or PearlDailyFreeAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new PearlDailyFreeAttemptLedger(keptEntries.ToImmutable());
        archivable = new PearlDailyFreeAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(PearlDailyFreeAttemptLedger? archive, IReadOnlyList<PearlDailyFreeAttemptEntry>? incoming, out PearlDailyFreeAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(PearlDailyFreeAttemptLedger? archive, IReadOnlyList<PearlDailyFreeAttemptEntry>? incoming, int maxEntries, out PearlDailyFreeAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (PearlDailyFreeAttemptPhase.Confirmed or PearlDailyFreeAttemptPhase.Rejected)) return false;
        var byDayKey = new Dictionary<string, PearlDailyFreeAttemptEntry>(StringComparer.Ordinal);
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byDayKey[entry.DayKey] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1
                || entry.SentUnixMs < 0 || entry.Phase is not (PearlDailyFreeAttemptPhase.Confirmed or PearlDailyFreeAttemptPhase.Rejected)) return false;
            if (entry.Phase == PearlDailyFreeAttemptPhase.Rejected)
            {
                if (entry.Rejection is < 0 or > (int)PearlDailyFreeRejectionCategory.AlreadyReceived) return false;
            }
            else if (entry.Rejection != -1) return false;
            if (byDayKey.TryGetValue(entry.DayKey, out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byDayKey[entry.DayKey] = entry;
        }
        if (byDayKey.Count > maxEntries) return false;
        var entries = byDayKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byDayKey.Count) return false;
        var candidate = new PearlDailyFreeAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }
}
