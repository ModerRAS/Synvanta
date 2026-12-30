using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.MaterialShop;

public enum MaterialShopPurchaseAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum MaterialShopPurchaseRejectionCategory
{
    ServerRejected = 0,
    InsufficientGold = 1,
    RowUnavailable = 2,
}

public sealed record MaterialShopPurchaseAttemptEntry(long AttemptId, string DayKey, long ShopId, long GoldCost, long SentUnixMs, MaterialShopPurchaseAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered material-shop purchase attempt ledger.</summary>
public sealed record MaterialShopPurchaseAttemptLedger(ImmutableArray<MaterialShopPurchaseAttemptEntry> Entries)
{
    public static readonly MaterialShopPurchaseAttemptLedger Empty = new(ImmutableArray<MaterialShopPurchaseAttemptEntry>.Empty);

    public bool Equals(MaterialShopPurchaseAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.ShopId != b.ShopId
                || a.GoldCost != b.GoldCost || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.ShopId); hash.Add(entry.GoldCost);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record MaterialShopPurchaseAttemptTransition(bool Accepted, string Reason, MaterialShopPurchaseAttemptLedger State);

/// <summary>
/// Pure default-off material-shop purchase attempt lifecycle. A purchase is reserved before any future
/// dispatch decision, then pending until an authoritative outcome is declared. At most one attempt per
/// (dayKey, shopId): a rejected or unknown-locked purchase is never retried the same day; confirmation
/// requires authoritative evidence declared by the caller. Pure only: no request.
/// </summary>
public static class MaterialShopPurchaseAttemptRules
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

    public static bool IsValid(MaterialShopPurchaseAttemptLedger? state) => IsValid(state, MaxKeptAttempts);

    public static bool IsValid(MaterialShopPurchaseAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || !IsValidDayKey(entry.DayKey) || entry.ShopId <= 0 || entry.GoldCost <= 0
                || entry.Phase is < MaterialShopPurchaseAttemptPhase.Reserved or > MaterialShopPurchaseAttemptPhase.Rejected
                || (entry.Phase == MaterialShopPurchaseAttemptPhase.Rejected
                    ? entry.Rejection is < (int)MaterialShopPurchaseRejectionCategory.ServerRejected or > (int)MaterialShopPurchaseRejectionCategory.RowUnavailable
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.ShopId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static MaterialShopPurchaseAttemptTransition Reserve(MaterialShopPurchaseAttemptLedger? state, long attemptId, string dayKey, long shopId, long goldCost, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        if (attemptId <= 0 || !IsValidDayKey(dayKey) || shopId <= 0 || goldCost <= 0 || sentUnixMs < 0)
            return Rejected(state, "material-shop-purchase-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "material-shop-purchase-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "material-shop-purchase-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.ShopId == shopId))
            return Rejected(state, "material-shop-purchase-attempt-shop-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "material-shop-purchase-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, shopId, goldCost, sentUnixMs, MaterialShopPurchaseAttemptPhase.Reserved, NoRejection));
        var next = new MaterialShopPurchaseAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        return new(true, "material-shop-purchase-attempt-reserved", next);
    }

    public static MaterialShopPurchaseAttemptTransition MarkPending(MaterialShopPurchaseAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "material-shop-purchase-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "material-shop-purchase-attempt-not-found");
        if (state!.Entries[i].Phase != MaterialShopPurchaseAttemptPhase.Reserved) return Rejected(state, "material-shop-purchase-attempt-not-reserved");
        return new(true, "material-shop-purchase-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MaterialShopPurchaseAttemptPhase.Pending }) });
    }

    public static MaterialShopPurchaseAttemptTransition MarkConfirmed(MaterialShopPurchaseAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "material-shop-purchase-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "material-shop-purchase-attempt-not-found");
        if (state!.Entries[i].Phase != MaterialShopPurchaseAttemptPhase.Pending) return Rejected(state, "material-shop-purchase-attempt-not-pending");
        return new(true, "material-shop-purchase-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MaterialShopPurchaseAttemptPhase.Confirmed }) });
    }

    public static MaterialShopPurchaseAttemptTransition MarkLockedUnknown(MaterialShopPurchaseAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "material-shop-purchase-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "material-shop-purchase-attempt-not-found");
        if (state!.Entries[i].Phase != MaterialShopPurchaseAttemptPhase.Pending) return Rejected(state, "material-shop-purchase-attempt-not-pending");
        return new(true, "material-shop-purchase-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MaterialShopPurchaseAttemptPhase.LockedUnknown }) });
    }

    public static MaterialShopPurchaseAttemptTransition MarkRejected(MaterialShopPurchaseAttemptLedger? state, long attemptId, MaterialShopPurchaseRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "material-shop-purchase-attempt-state-invalid");
        if (attemptId <= 0 || category is < MaterialShopPurchaseRejectionCategory.ServerRejected or > MaterialShopPurchaseRejectionCategory.RowUnavailable)
            return Rejected(state, "material-shop-purchase-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "material-shop-purchase-attempt-not-found");
        if (state!.Entries[i].Phase != MaterialShopPurchaseAttemptPhase.Pending) return Rejected(state, "material-shop-purchase-attempt-not-pending");
        return new(true, "material-shop-purchase-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MaterialShopPurchaseAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Shop ids attempted on a day, feeding the one-attempt-per-(day, shop) gate.</summary>
    public static IReadOnlyList<long> AttemptedShopIdsForDay(MaterialShopPurchaseAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.ShopId).Distinct().OrderBy(id => id).ToArray();
    }

    /// <summary>Shop ids locked by an unknown result on a day; never retried that day.</summary>
    public static IReadOnlyList<long> LockedShopIdsForDay(MaterialShopPurchaseAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || !IsValidDayKey(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Phase == MaterialShopPurchaseAttemptPhase.LockedUnknown).Select(e => e.ShopId).Distinct().OrderBy(id => id).ToArray();
    }

    public static bool TryPartition(MaterialShopPurchaseAttemptLedger? state, string? currentDayKey, out MaterialShopPurchaseAttemptLedger? kept, out MaterialShopPurchaseAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<MaterialShopPurchaseAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<MaterialShopPurchaseAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is MaterialShopPurchaseAttemptPhase.Confirmed or MaterialShopPurchaseAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new MaterialShopPurchaseAttemptLedger(keptEntries.ToImmutable());
        archivable = new MaterialShopPurchaseAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(MaterialShopPurchaseAttemptLedger? archive, IReadOnlyList<MaterialShopPurchaseAttemptEntry>? incoming, out MaterialShopPurchaseAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(MaterialShopPurchaseAttemptLedger? archive, IReadOnlyList<MaterialShopPurchaseAttemptEntry>? incoming, int maxEntries, out MaterialShopPurchaseAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (MaterialShopPurchaseAttemptPhase.Confirmed or MaterialShopPurchaseAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, long), MaterialShopPurchaseAttemptEntry>();
        var seenAttemptIds = new HashSet<long>();
        foreach (var entry in archive.Entries)
        {
            byKey[(entry.DayKey, entry.ShopId)] = entry;
            seenAttemptIds.Add(entry.AttemptId);
        }
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.AttemptId < 1 || entry.ShopId < 1 || entry.GoldCost <= 0
                || entry.SentUnixMs < 0 || entry.Phase is not (MaterialShopPurchaseAttemptPhase.Confirmed or MaterialShopPurchaseAttemptPhase.Rejected)) return false;
            if (entry.Phase == MaterialShopPurchaseAttemptPhase.Rejected)
            {
                if (entry.Rejection is < (int)MaterialShopPurchaseRejectionCategory.ServerRejected or > (int)MaterialShopPurchaseRejectionCategory.RowUnavailable) return false;
            }
            else if (entry.Rejection != NoRejection) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.ShopId), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!seenAttemptIds.Add(entry.AttemptId)) return false;
            byKey[(entry.DayKey, entry.ShopId)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new MaterialShopPurchaseAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static int Find(MaterialShopPurchaseAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static MaterialShopPurchaseAttemptTransition Rejected(MaterialShopPurchaseAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : MaterialShopPurchaseAttemptLedger.Empty);
}
