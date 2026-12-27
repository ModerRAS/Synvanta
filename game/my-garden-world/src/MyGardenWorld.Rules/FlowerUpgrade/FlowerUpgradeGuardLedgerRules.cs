using System.Globalization;

namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeLedgerPhase { Pending = 1, InFlight = 2, Confirmed = 3, Failed = 4, Unknown = 5 }

public sealed record FlowerUpgradeLedgerPending(long FlowerId, int Level, long GoldCost, long EliteItemId, long EliteCost, FlowerUpgradeLedgerPhase Phase);

public sealed record FlowerUpgradeGuardLedgerState(string DayKey, int AttemptsToday, long GoldSpentToday, FlowerUpgradeLedgerPending? Pending);

public sealed record FlowerUpgradeLedgerTransition(bool Accepted, string Reason, FlowerUpgradeGuardLedgerState? State);

/// <summary>Immutable day counters and in-flight reservation rules in memory only. No file/database persistence.</summary>
public static class FlowerUpgradeGuardLedgerRules
{
    public static FlowerUpgradeLedgerTransition ReadDay(FlowerUpgradeGuardLedgerState? state, long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (!TryDayKey(nowUnixMs, timeZone, out var today)) return Reject("flower-upgrade-ledger-clock-invalid", state);
        if (state is null) return new(true, "flower-upgrade-ledger-empty-day", new(today, 0, 0, null));
        if (!IsValidState(state)) return Reject("flower-upgrade-ledger-state-invalid", state);
        if (state.DayKey != today) return new(true, "flower-upgrade-ledger-day-rolled", new(today, 0, 0, null));
        return new(true, "flower-upgrade-ledger-same-day", state);
    }

    public static FlowerUpgradeLedgerTransition Prepare(FlowerUpgradeGuardLedgerState? state, long nowUnixMs, TimeZoneInfo timeZone,
        FlowerUpgradeCostRow? cost)
    {
        var day = ReadDay(state, nowUnixMs, timeZone);
        if (!day.Accepted || day.State is null) return day;
        var current = day.State;
        if (cost is null || cost.FlowerId <= 0 || cost.CurrentLevel < 1 || cost.GoldCost <= 0 || cost.EliteItemId <= 0 || cost.EliteCost <= 0)
            return Reject("flower-upgrade-ledger-cost-invalid", current);
        if (current.Pending is { Phase: not FlowerUpgradeLedgerPhase.Confirmed })
            return Reject("flower-upgrade-ledger-pending-blocks", current);
        if (current.AttemptsToday == int.MaxValue || current.GoldSpentToday > long.MaxValue - cost.GoldCost)
            return Reject("flower-upgrade-ledger-arithmetic-overflow", current);
        var pending = new FlowerUpgradeLedgerPending(cost.FlowerId, cost.CurrentLevel, cost.GoldCost, cost.EliteItemId, cost.EliteCost, FlowerUpgradeLedgerPhase.Pending);
        return new(true, "flower-upgrade-ledger-attempt-reserved", new(current.DayKey, current.AttemptsToday + 1, current.GoldSpentToday + cost.GoldCost, pending));
    }

    public static FlowerUpgradeLedgerTransition MarkInFlight(FlowerUpgradeGuardLedgerState? state) =>
        state?.Pending is { Phase: FlowerUpgradeLedgerPhase.Pending } pending
            ? new(true, "flower-upgrade-ledger-in-flight", state with { Pending = pending with { Phase = FlowerUpgradeLedgerPhase.InFlight } })
            : Reject("flower-upgrade-ledger-in-flight-not-allowed", state);

    public static FlowerUpgradeLedgerTransition Settle(FlowerUpgradeGuardLedgerState? state, FlowerUpgradeLedgerPhase outcome) =>
        outcome is FlowerUpgradeLedgerPhase.Confirmed or FlowerUpgradeLedgerPhase.Failed or FlowerUpgradeLedgerPhase.Unknown
            && state?.Pending is { Phase: FlowerUpgradeLedgerPhase.InFlight } pending
            ? new(true, "flower-upgrade-ledger-settled", state with { Pending = pending with { Phase = outcome } })
            : Reject("flower-upgrade-ledger-settle-not-allowed", state);

    public static bool IsBlocked(FlowerUpgradeGuardLedgerState? state, long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        return state is not null && TryDayKey(nowUnixMs, timeZone, out var today) && state.DayKey == today
            && state.Pending is { Phase: not FlowerUpgradeLedgerPhase.Confirmed };
    }

    public static bool IsValidState(FlowerUpgradeGuardLedgerState? state) =>
        state is not null && state.AttemptsToday >= 0 && state.GoldSpentToday >= 0
        && DateOnly.TryParseExact(state.DayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        && (state.Pending is null || state.Pending is { FlowerId: > 0, Level: >= 1, GoldCost: > 0, EliteItemId: > 0, EliteCost: > 0 }
            && state.Pending.Phase is >= FlowerUpgradeLedgerPhase.Pending and <= FlowerUpgradeLedgerPhase.Unknown);

    private static bool TryDayKey(long nowUnixMs, TimeZoneInfo timeZone, out string dayKey)
    {
        dayKey = string.Empty;
        try
        {
            if (nowUnixMs <= 0) return false;
            dayKey = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).DateTime)
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException) { return false; }
    }

    private static FlowerUpgradeLedgerTransition Reject(string reason, FlowerUpgradeGuardLedgerState? state) => new(false, reason, state);
}
