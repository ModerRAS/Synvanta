using System.Collections.Immutable;

namespace MyGardenWorld.Rules.BenefitBox;

public enum BenefitBoxDrawAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum BenefitBoxDrawRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    ExperienceGuard = 2
}

public sealed record BenefitBoxDrawAttemptEntry(
    long AttemptId,
    string DayKey,
    long DrawNo,
    long SentUnixMs,
    BenefitBoxDrawAttemptPhase Phase,
    int Rejection);

public sealed record BenefitBoxDrawAttemptLedger(ImmutableArray<BenefitBoxDrawAttemptEntry> Entries)
{
    public static BenefitBoxDrawAttemptLedger Empty => new(ImmutableArray<BenefitBoxDrawAttemptEntry>.Empty);
}

public readonly record struct BenefitBoxDrawAttemptTransition(
    bool Accepted,
    BenefitBoxDrawAttemptLedger? State,
    string Reason)
{
    public static BenefitBoxDrawAttemptTransition AcceptedState(BenefitBoxDrawAttemptLedger state) => new(true, state, "");
    public static BenefitBoxDrawAttemptTransition Rejected(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure default-off benefit-box draw attempt lifecycle (BB-01/BB-04/BB-06). A draw attempt is keyed by
/// (dayKey, drawNo): at most one attempt per draw number per local day. Reserving records write intent
/// before any future dispatch decision; phases advance only on caller-declared dispatch or authoritative
/// outcome. The ledger fails closed at <see cref="MaxKeptAttempts"/> instead of truncating, so Pending
/// results stay settleable and LockedUnknown/Rejected locks are never forgotten.
/// </summary>
public static class BenefitBoxDrawAttemptRules
{
    public const int MaxKeptAttempts = 500;

    /// <summary>Per-month archive shard capacity. Independent of the live ledger cap
    /// (<see cref="MaxKeptAttempts"/>): archiving is bounded per yyyy-MM shard, not by the
    /// live ledger's limit, so a full live ledger can still be archived month by month.</summary>
    public const int MaxArchivedAttemptsPerMonth = 500;

    /// <summary>Day keys are contractually yyyy-MM-dd calendar dates. The nonblank-only
    /// check that used to suffice is not enough for monthly archive sharding, which keys
    /// shards on the first seven characters; a malformed key would shard arbitrarily.</summary>
    public static bool IsValidDayKey(string? dayKey)
    {
        if (string.IsNullOrWhiteSpace(dayKey) || dayKey.Length != 10) return false;
        return DateTime.TryParseExact(dayKey, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) == dayKey;
    }

    public static bool IsValid(BenefitBoxDrawAttemptLedger? ledger)
        => IsValid(ledger, MaxKeptAttempts);

    /// <summary>Validity with an explicit entry cap. Archive shards use their monthly cap
    /// (<see cref="MaxArchivedAttemptsPerMonth"/>) instead of the live ledger cap, so the cap
    /// is a parameter here rather than a constant baked into the check.</summary>
    public static bool IsValid(BenefitBoxDrawAttemptLedger? ledger, int maxEntries)
    {
        if (ledger is null || ledger.Entries.IsDefault) return false;
        if (maxEntries < 0 || ledger.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in ledger.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || !IsValidDayKey(entry.DayKey)
                || entry.DrawNo <= 0 || entry.SentUnixMs < 0 || !Enum.IsDefined(entry.Phase)) return false;
            if (entry.Phase == BenefitBoxDrawAttemptPhase.Rejected)
            {
                if (entry.Rejection < 0 || entry.Rejection > (int)BenefitBoxDrawRejectionCategory.ExperienceGuard) return false;
            }
            else if (entry.Rejection != -1) return false;
            if (!seenKeys.Add((entry.DayKey, entry.DrawNo))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static BenefitBoxDrawAttemptTransition Reserve(BenefitBoxDrawAttemptLedger? state, long attemptId, string? dayKey, long drawNo, long sentUnixMs)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || drawNo <= 0 || sentUnixMs < 0)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-input");
        foreach (var entry in state!.Entries)
        {
            if (entry.AttemptId == attemptId) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-duplicate-attempt-id");
            if (entry.DayKey == dayKey && entry.DrawNo == drawNo)
                return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-draw-day-already-attempted");
        }
        if (state.Entries.Length >= MaxKeptAttempts)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-ledger-full");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-id-not-increasing");
        var next = new BenefitBoxDrawAttemptLedger(
            state.Entries.Add(new BenefitBoxDrawAttemptEntry(attemptId, dayKey, drawNo, sentUnixMs, BenefitBoxDrawAttemptPhase.Reserved, -1)));
        if (!IsValid(next)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        return BenefitBoxDrawAttemptTransition.AcceptedState(next);
    }

    public static BenefitBoxDrawAttemptTransition MarkPending(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Reserved)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-reserved");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.Pending));
    }

    public static BenefitBoxDrawAttemptTransition MarkConfirmed(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.Confirmed));
    }

    public static BenefitBoxDrawAttemptTransition MarkLockedUnknown(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.LockedUnknown));
    }

    public static BenefitBoxDrawAttemptTransition MarkRejected(BenefitBoxDrawAttemptLedger? state, long attemptId, BenefitBoxDrawRejectionCategory category)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        if (!Enum.IsDefined(category)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-rejection");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        var entries = state.Entries.SetItem(index, state!.Entries[index] with { Phase = BenefitBoxDrawAttemptPhase.Rejected, Rejection = (int)category });
        return BenefitBoxDrawAttemptTransition.AcceptedState(new BenefitBoxDrawAttemptLedger(entries));
    }

    public static SortedSet<long> AttemptedDrawNosForDay(BenefitBoxDrawAttemptLedger? state, string? dayKey)
    {
        var result = new SortedSet<long>();
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return result;
        foreach (var entry in state!.Entries) if (entry.DayKey == dayKey) result.Add(entry.DrawNo);
        return result;
    }

    /// <summary>Splits a live ledger into entries that may be archived (Confirmed on a day other
    /// than <paramref name="currentDayKey"/>) and the entries that must stay live. LockedUnknown
    /// and Rejected entries are locks and are never archived; Reserved/Pending and same-day
    /// Confirmed entries stay live. Returns false when the ledger is invalid or the day key is
    /// not a yyyy-MM-dd date.</summary>
    public static bool TryPartition(BenefitBoxDrawAttemptLedger? state, string? currentDayKey, out BenefitBoxDrawAttemptLedger? kept, out BenefitBoxDrawAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<BenefitBoxDrawAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<BenefitBoxDrawAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (entry.Phase == BenefitBoxDrawAttemptPhase.Confirmed && entry.DayKey != currentDayKey)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new BenefitBoxDrawAttemptLedger(keptEntries.ToImmutable());
        archivable = new BenefitBoxDrawAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    /// <summary>Archive merge under the live entry cap. See the capacity-parameter overload for
    /// the contract; monthly shards use <see cref="MaxArchivedAttemptsPerMonth"/> instead.</summary>
    public static bool TryMergeArchive(BenefitBoxDrawAttemptLedger? archive, IReadOnlyList<BenefitBoxDrawAttemptEntry>? incoming, out BenefitBoxDrawAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxKeptAttempts, out merged);

    /// <summary>Merges archived entries into an existing archive ledger, deduplicating by
    /// (DayKey, DrawNo). An incoming entry whose key already exists with different content is a
    /// conflict and fails; a duplicate key with identical content is skipped, which makes a
    /// retried archive write idempotent. Archives hold Confirmed entries only: any non-Confirmed
    /// entry, incoming or already archived, fails the merge. A duplicate AttemptId with a
    /// different (DayKey, DrawNo) key also fails, so an archived id can never be re-issued.
    /// Returns false when either input is invalid, the merged ledger would exceed
    /// <paramref name="maxEntries"/>, or the merge is not valid.</summary>
    public static bool TryMergeArchive(BenefitBoxDrawAttemptLedger? archive, IReadOnlyList<BenefitBoxDrawAttemptEntry>? incoming, int maxEntries, out BenefitBoxDrawAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase != BenefitBoxDrawAttemptPhase.Confirmed) return false;
        var byKey = new Dictionary<(string, long), BenefitBoxDrawAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive!.Entries) byKey[(entry.DayKey, entry.DrawNo)] = entry;
        foreach (var entry in archive.Entries) seenAttemptIds.Add(entry.AttemptId);
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.DrawNo < 1
                || !Enum.IsDefined(entry.Phase) || entry.Phase != BenefitBoxDrawAttemptPhase.Confirmed || entry.Rejection != -1) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.DrawNo), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.DrawNo)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new BenefitBoxDrawAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static BenefitBoxDrawAttemptLedger WithPhase(BenefitBoxDrawAttemptLedger state, int index, BenefitBoxDrawAttemptPhase phase) =>
        new(state.Entries.SetItem(index, state!.Entries[index] with { Phase = phase }));

    private static int IndexOf(BenefitBoxDrawAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }
}
