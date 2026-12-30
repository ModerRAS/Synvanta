using System.Collections.Immutable;
using System.Globalization;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Durable intent ledger for one material-shop refresh attempt (gs.shopCultivate.refresh). One attempt per (dayKey, refreshNo); rejected or unknown attempts lock the refresh number for the day. No request is sent here.</summary>
public static class MaterialShopRefreshAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int MaxArchivedAttemptsPerMonth = 500;

    public static bool IsValid(MaterialShopRefreshAttemptLedger? ledger) => IsValid(ledger, MaxKeptAttempts);

    public static bool IsValid(MaterialShopRefreshAttemptLedger? ledger, int maxEntries)
    {
        if (ledger is null || ledger.Entries.IsDefault) return false;
        if (maxEntries < 0 || ledger.Entries.Length > maxEntries) return false;
        var seenKeys = new HashSet<(string, int)>();
        foreach (var entry in ledger.Entries)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.RefreshNo < 1
                || entry.ExpectedCostYuanbao < 0 || entry.ExpectedMrCountAfter < 0
                || entry.Phase is < MaterialShopRefreshAttemptPhase.Reserved or > MaterialShopRefreshAttemptPhase.Rejected) return false;
            if (entry.Phase == MaterialShopRefreshAttemptPhase.Rejected)
            {
                if (entry.Rejection is null || entry.Rejection is < MaterialShopRefreshRejection.ServerRejected or > MaterialShopRefreshRejection.CostOverLimit) return false;
            }
            else if (entry.Rejection is not null) return false;
            if (!seenKeys.Add((entry.DayKey, entry.RefreshNo))) return false;
        }
        return true;
    }

    public static bool TryReserve(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, int expectedCostYuanbao, long expectedMrCountAfter, out MaterialShopRefreshAttemptLedger updated, out string reason)
    {
        updated = ledger;
        if (!IsValid(ledger))
        {
            reason = "material-shop-refresh-attempt-state-invalid";
            return false;
        }
        if (!IsValidDayKey(dayKey) || refreshNo < 1 || expectedCostYuanbao < 0 || expectedMrCountAfter < 0)
        {
            reason = "material-shop-refresh-attempt-invalid";
            return false;
        }
        if (ledger.Entries.Any(e => e.DayKey == dayKey && e.RefreshNo == refreshNo))
        {
            reason = "material-shop-refresh-attempt-already-recorded";
            return false;
        }
        if (ledger.Entries.Length >= MaxKeptAttempts)
        {
            reason = "material-shop-refresh-attempt-ledger-full";
            return false;
        }
        var next = ledger with { Entries = ledger.Entries.Add(new MaterialShopRefreshAttemptEntry(dayKey, refreshNo, expectedCostYuanbao, expectedMrCountAfter, MaterialShopRefreshAttemptPhase.Reserved, null)) };
        if (!IsValid(next))
        {
            updated = ledger;
            reason = "material-shop-refresh-attempt-state-invalid";
            return false;
        }
        updated = next;
        reason = "material-shop-refresh-attempt-reserved";
        return true;
    }

    public static bool TryMarkPending(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, out MaterialShopRefreshAttemptLedger updated, out string reason) =>
        TryTransition(ledger, dayKey, refreshNo, MaterialShopRefreshAttemptPhase.Reserved, MaterialShopRefreshAttemptPhase.Pending, null, out updated, out reason);

    public static bool TryMarkConfirmed(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, out MaterialShopRefreshAttemptLedger updated, out string reason) =>
        TryTransition(ledger, dayKey, refreshNo, MaterialShopRefreshAttemptPhase.Pending, MaterialShopRefreshAttemptPhase.Confirmed, null, out updated, out reason);

    public static bool TryMarkLockedUnknown(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, out MaterialShopRefreshAttemptLedger updated, out string reason) =>
        TryTransition(ledger, dayKey, refreshNo, MaterialShopRefreshAttemptPhase.Pending, MaterialShopRefreshAttemptPhase.LockedUnknown, null, out updated, out reason);

    public static bool TryMarkRejected(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, MaterialShopRefreshRejection rejection, out MaterialShopRefreshAttemptLedger updated, out string reason)
    {
        if (!Enum.IsDefined(rejection))
        {
            updated = ledger;
            reason = "material-shop-refresh-attempt-rejection-invalid";
            return false;
        }
        return TryTransition(ledger, dayKey, refreshNo, MaterialShopRefreshAttemptPhase.Pending, MaterialShopRefreshAttemptPhase.Rejected, rejection, out updated, out reason);
    }

    private static bool TryTransition(MaterialShopRefreshAttemptLedger ledger, string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase from, MaterialShopRefreshAttemptPhase to, MaterialShopRefreshRejection? rejection, out MaterialShopRefreshAttemptLedger updated, out string reason)
    {
        updated = ledger;
        if (!IsValid(ledger))
        {
            reason = "material-shop-refresh-attempt-state-invalid";
            return false;
        }
        if (!IsValidDayKey(dayKey) || refreshNo < 1)
        {
            reason = "material-shop-refresh-attempt-invalid";
            return false;
        }
        var index = -1;
        for (var i = 0; i < ledger.Entries.Length; i++)
        {
            if (ledger.Entries[i].DayKey == dayKey && ledger.Entries[i].RefreshNo == refreshNo)
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            reason = "material-shop-refresh-attempt-not-found";
            return false;
        }
        if (ledger.Entries[index].Phase != from)
        {
            reason = "material-shop-refresh-attempt-phase-mismatch";
            return false;
        }
        var entries = ledger.Entries.ToBuilder();
        entries[index] = ledger.Entries[index] with { Phase = to, Rejection = rejection };
        var next = ledger with { Entries = entries.ToImmutable() };
        if (!IsValid(next))
        {
            updated = ledger;
            reason = "material-shop-refresh-attempt-state-invalid";
            return false;
        }
        updated = next;
        reason = to switch
        {
            MaterialShopRefreshAttemptPhase.Pending => "material-shop-refresh-attempt-pending",
            MaterialShopRefreshAttemptPhase.Confirmed => "material-shop-refresh-attempt-confirmed",
            MaterialShopRefreshAttemptPhase.LockedUnknown => "material-shop-refresh-attempt-locked-unknown",
            MaterialShopRefreshAttemptPhase.Rejected => "material-shop-refresh-attempt-rejected",
            _ => "material-shop-refresh-attempt-transition-invalid",
        };
        return true;
    }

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

    public static bool TryPartition(MaterialShopRefreshAttemptLedger? state, string? currentDayKey, out MaterialShopRefreshAttemptLedger? kept, out MaterialShopRefreshAttemptLedger? archivable)
    {
        kept = null;
        archivable = null;
        if (!IsValid(state) || !IsValidDayKey(currentDayKey)) return false;
        if (!DateOnly.TryParseExact(currentDayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDay)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if (!DateOnly.TryParseExact(entry.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)) return false;
            if (entryDay < currentDay && entry.Phase is MaterialShopRefreshAttemptPhase.Confirmed or MaterialShopRefreshAttemptPhase.Rejected)
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new MaterialShopRefreshAttemptLedger(keptEntries.ToImmutable());
        archivable = new MaterialShopRefreshAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(MaterialShopRefreshAttemptLedger? archive, IReadOnlyList<MaterialShopRefreshAttemptEntry>? incoming, out MaterialShopRefreshAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerMonth, out merged);

    public static bool TryMergeArchive(MaterialShopRefreshAttemptLedger? archive, IReadOnlyList<MaterialShopRefreshAttemptEntry>? incoming, int maxEntries, out MaterialShopRefreshAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        foreach (var entry in archive!.Entries)
            if (entry.Phase is not (MaterialShopRefreshAttemptPhase.Confirmed or MaterialShopRefreshAttemptPhase.Rejected)) return false;
        var byKey = new Dictionary<(string, int), MaterialShopRefreshAttemptEntry>();
        foreach (var entry in archive.Entries) byKey[(entry.DayKey, entry.RefreshNo)] = entry;
        foreach (var entry in incoming)
        {
            if (entry is null || !IsValidDayKey(entry.DayKey) || entry.RefreshNo < 1 || entry.ExpectedCostYuanbao < 0 || entry.ExpectedMrCountAfter < 0
                || entry.Phase is not (MaterialShopRefreshAttemptPhase.Confirmed or MaterialShopRefreshAttemptPhase.Rejected)) return false;
            if (entry.Phase == MaterialShopRefreshAttemptPhase.Rejected)
            {
                if (entry.Rejection is null or < MaterialShopRefreshRejection.ServerRejected or > MaterialShopRefreshRejection.CostOverLimit) return false;
            }
            else if (entry.Rejection is not null) return false;
            if (byKey.TryGetValue((entry.DayKey, entry.RefreshNo), out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            byKey[(entry.DayKey, entry.RefreshNo)] = entry;
        }
        if (byKey.Count > maxEntries) return false;
        var entries = byKey.Values.OrderBy(e => e.DayKey, StringComparer.Ordinal).ThenBy(e => e.RefreshNo).ToImmutableArray();
        if (entries.Length != byKey.Count) return false;
        var candidate = new MaterialShopRefreshAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }
}

public enum MaterialShopRefreshAttemptPhase
{
    Reserved,
    Pending,
    Confirmed,
    LockedUnknown,
    Rejected,
}

public enum MaterialShopRefreshRejection
{
    ServerRejected,
    EvidenceInsufficient,
    CostOverLimit,
}

public sealed record MaterialShopRefreshAttemptEntry(string DayKey, int RefreshNo, int ExpectedCostYuanbao, long ExpectedMrCountAfter, MaterialShopRefreshAttemptPhase Phase, MaterialShopRefreshRejection? Rejection);

public sealed record MaterialShopRefreshAttemptLedger(ImmutableArray<MaterialShopRefreshAttemptEntry> Entries)
{
    public static MaterialShopRefreshAttemptLedger Empty { get; } = new(ImmutableArray<MaterialShopRefreshAttemptEntry>.Empty);
}
