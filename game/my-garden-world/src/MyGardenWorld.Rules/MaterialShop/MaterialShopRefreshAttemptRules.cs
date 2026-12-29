using System.Collections.Immutable;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Durable intent ledger for one material-shop refresh attempt (gs.shopCultivate.refresh). One attempt per (dayKey, refreshNo); rejected or unknown attempts lock the refresh number for the day. No request is sent here.</summary>
public static class MaterialShopRefreshAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(MaterialShopRefreshAttemptLedger? ledger)
    {
        if (ledger is null || ledger.Entries.IsDefault) return false;
        if (ledger.Entries.Length > MaxKeptAttempts) return false;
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

    private static bool IsValidDayKey(string? dayKey) =>
        !string.IsNullOrWhiteSpace(dayKey) && dayKey.Length == 10 && dayKey[4] == '-' && dayKey[7] == '-' &&
        char.IsAsciiDigit(dayKey[0]) && char.IsAsciiDigit(dayKey[1]) && char.IsAsciiDigit(dayKey[2]) && char.IsAsciiDigit(dayKey[3]) &&
        char.IsAsciiDigit(dayKey[5]) && char.IsAsciiDigit(dayKey[6]) && char.IsAsciiDigit(dayKey[8]) && char.IsAsciiDigit(dayKey[9]);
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
