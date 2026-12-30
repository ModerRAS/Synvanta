using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.GardenWater;

public enum FreeWaterAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum FreeWaterRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    AlreadyReceived = 2
}

public sealed record FreeWaterAttemptEntry(
    long AttemptId,
    string DayKey,
    long SlotIndex,
    long SentUnixMs,
    FreeWaterAttemptPhase Phase,
    int Rejection);

public sealed record FreeWaterAttemptLedger(ImmutableArray<FreeWaterAttemptEntry> Entries)
{
    public static FreeWaterAttemptLedger Empty => new(ImmutableArray<FreeWaterAttemptEntry>.Empty);
}

public readonly record struct FreeWaterAttemptTransition(
    bool Accepted,
    FreeWaterAttemptLedger? State,
    string Reason)
{
    public static FreeWaterAttemptTransition AcceptedState(FreeWaterAttemptLedger state) => new(true, state, "");
    public static FreeWaterAttemptTransition Rejected(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure default-off free-water receive attempt lifecycle (W-04/W-05/W-06/W-08). An attempt is keyed by
/// (dayKey, slotIndex): each configured time-window slot may be attempted at most once per local day.
/// Reserving records write intent before any future dispatch decision; confirmation requires an explicit
/// caller declaration of authoritative evidence (authoritative water increase or the slot entering the
/// server recvIdx). The ledger fails closed at <see cref="MaxKeptAttempts"/> instead of truncating, so
/// Pending results stay settleable and LockedUnknown/Rejected locks are never forgotten. No request is sent here.
/// </summary>
public static class FreeWaterAttemptRules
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
        return DateOnly.TryParseExact(monthKey + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }

    public static bool IsValid(FreeWaterAttemptLedger? ledger) => IsValid(ledger, MaxKeptAttempts);

    public static bool IsValid(FreeWaterAttemptLedger? ledger, int maxEntries)
    {
        if (ledger is null || ledger.Entries.IsDefault) return false;
        if (maxEntries < 0 || ledger.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in ledger.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || !IsValidDayKey(entry.DayKey)
                || entry.SlotIndex < 0 || entry.SentUnixMs < 0
                || entry.Phase is < FreeWaterAttemptPhase.Reserved or > FreeWaterAttemptPhase.Rejected) return false;
            if (entry.Phase == FreeWaterAttemptPhase.Rejected)
            {
                if (entry.Rejection < 0 || entry.Rejection > (int)FreeWaterRejectionCategory.AlreadyReceived) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (!seenKeys.Add((entry.DayKey, entry.SlotIndex))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FreeWaterAttemptTransition Reserve(FreeWaterAttemptLedger? state, long attemptId, string? dayKey, long slotIndex, long sentUnixMs)
    {
        if (!IsValid(state)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        if (attemptId <= 0 || !IsValidDayKey(dayKey) || slotIndex < 0 || sentUnixMs < 0)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-input");
        foreach (var entry in state!.Entries)
        {
            if (entry.AttemptId == attemptId) return FreeWaterAttemptTransition.Rejected("free-water-attempt-duplicate-attempt-id");
            if (entry.DayKey == dayKey && entry.SlotIndex == slotIndex)
                return FreeWaterAttemptTransition.Rejected("free-water-attempt-slot-day-already-attempted");
        }
        if (state.Entries.Length >= MaxKeptAttempts)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-ledger-full");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-id-not-increasing");
        var next = new FreeWaterAttemptLedger(
            state.Entries.Add(new FreeWaterAttemptEntry(attemptId, dayKey!, slotIndex, sentUnixMs, FreeWaterAttemptPhase.Reserved, NoRejection)));
        if (!IsValid(next)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        return FreeWaterAttemptTransition.AcceptedState(next);
    }

    public static FreeWaterAttemptTransition MarkPending(FreeWaterAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return FreeWaterAttemptTransition.Rejected("free-water-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != FreeWaterAttemptPhase.Reserved)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-not-reserved");
        return FreeWaterAttemptTransition.AcceptedState(WithPhase(state, index, FreeWaterAttemptPhase.Pending));
    }

    public static FreeWaterAttemptTransition MarkConfirmed(FreeWaterAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return FreeWaterAttemptTransition.Rejected("free-water-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != FreeWaterAttemptPhase.Pending)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-not-pending");
        return FreeWaterAttemptTransition.AcceptedState(WithPhase(state, index, FreeWaterAttemptPhase.Confirmed));
    }

    public static FreeWaterAttemptTransition MarkLockedUnknown(FreeWaterAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return FreeWaterAttemptTransition.Rejected("free-water-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != FreeWaterAttemptPhase.Pending)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-not-pending");
        return FreeWaterAttemptTransition.AcceptedState(WithPhase(state, index, FreeWaterAttemptPhase.LockedUnknown));
    }

    public static FreeWaterAttemptTransition MarkRejected(FreeWaterAttemptLedger? state, long attemptId, FreeWaterRejectionCategory category)
    {
        if (!IsValid(state)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-ledger");
        if (!Enum.IsDefined(category)) return FreeWaterAttemptTransition.Rejected("free-water-attempt-invalid-rejection");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return FreeWaterAttemptTransition.Rejected("free-water-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != FreeWaterAttemptPhase.Pending)
            return FreeWaterAttemptTransition.Rejected("free-water-attempt-not-pending");
        var entries = state.Entries.SetItem(index, state!.Entries[index] with { Phase = FreeWaterAttemptPhase.Rejected, Rejection = (int)category });
        return FreeWaterAttemptTransition.AcceptedState(new FreeWaterAttemptLedger(entries));
    }

    public static SortedSet<long> AttemptedSlotIndicesForDay(FreeWaterAttemptLedger? state, string? dayKey)
    {
        var result = new SortedSet<long>();
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return result;
        foreach (var entry in state!.Entries) if (entry.DayKey == dayKey) result.Add(entry.SlotIndex);
        return result;
    }

    public static bool TryPartition(FreeWaterAttemptLedger? state, string? currentDayKey, out FreeWaterAttemptLedger? kept, out FreeWaterAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<FreeWaterAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<FreeWaterAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is FreeWaterAttemptPhase.Confirmed or FreeWaterAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new FreeWaterAttemptLedger(keptEntries.ToImmutable());
        archivable = new FreeWaterAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(FreeWaterAttemptLedger? archive, IReadOnlyList<FreeWaterAttemptEntry>? incoming, out FreeWaterAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(FreeWaterAttemptLedger? archive, IReadOnlyList<FreeWaterAttemptEntry>? incoming, int maxEntries, out FreeWaterAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (FreeWaterAttemptPhase.Confirmed or FreeWaterAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, long), FreeWaterAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byKey[(entry.DayKey, entry.SlotIndex)] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.SlotIndex < 0
                || entry.SentUnixMs < 0 || entry.Phase is not (FreeWaterAttemptPhase.Confirmed or FreeWaterAttemptPhase.Rejected)) return false;
            if (entry.Phase == FreeWaterAttemptPhase.Rejected)
            {
                if (entry.Rejection < 0 || entry.Rejection > (int)FreeWaterRejectionCategory.AlreadyReceived) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.SlotIndex), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.SlotIndex)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new FreeWaterAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static FreeWaterAttemptLedger WithPhase(FreeWaterAttemptLedger state, int index, FreeWaterAttemptPhase phase) =>
        new(state.Entries.SetItem(index, state!.Entries[index] with { Phase = phase }));

    private static int IndexOf(FreeWaterAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }
}
