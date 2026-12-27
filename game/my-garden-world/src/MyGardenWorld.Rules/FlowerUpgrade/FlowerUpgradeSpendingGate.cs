namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>New behavior has only closed/guard. Legacy and unknown raw modes never enable writes.</summary>
public enum FlowerUpgradeMode { Disabled = 0, Guard = 1 }

public sealed record FlowerUpgradeGuardSettings(
    long MinGold = 10_000,
    long MinEssence = 10,
    int MaxPerRun = 1,
    int MaxPerDay = 1,
    long MaxGoldPerDay = 10_000,
    int MaxPaybackDays = 3,
    int WaterDropsPerDay = 720,
    decimal SellPriceRate = 0.45m,
    long RejectionCooldownMilliseconds = 300_000)
{
    public static FlowerUpgradeGuardSettings Default { get; } = new();
    public bool IsValid => MinGold >= 0 && MinEssence >= 0 && MaxPerRun >= 1 && MaxPerDay >= 1 && MaxGoldPerDay >= 0
        && MaxPaybackDays >= 1 && WaterDropsPerDay > 0 && SellPriceRate > 0m && SellPriceRate <= 1m
        && RejectionCooldownMilliseconds >= 0;
}

public sealed record FlowerUpgradeSpendingDecision(
    bool Allowed,
    string Reason,
    long? ProjectedGold,
    long? ProjectedEssence,
    long? DailyGoldAfter);

/// <summary>
/// Only the reserve/quota portion of the guard: mode, post-upgrade gold/essence reserves, per-run/day counts,
/// and daily gold cap. It does not evaluate whitelist, planting state, per-drop gain, or payback estimates.
/// </summary>
public static class FlowerUpgradeSpendingGate
{
    public static FlowerUpgradeMode ParseMode(string? raw) =>
        string.Equals(raw, "guard", StringComparison.Ordinal) ? FlowerUpgradeMode.Guard : FlowerUpgradeMode.Disabled;

    public static FlowerUpgradeSpendingDecision Evaluate(
        string? rawMode,
        FlowerUpgradeGuardSettings? settings,
        long currentGold,
        long currentEssence,
        long goldCost,
        long essenceCost,
        int upgradesThisRun,
        int upgradesToday,
        long goldSpentToday)
    {
        settings ??= FlowerUpgradeGuardSettings.Default;
        if (ParseMode(rawMode) != FlowerUpgradeMode.Guard) return Deny("flower-upgrade-guard-disabled");
        if (!settings.IsValid) return Deny("flower-upgrade-settings-invalid");
        if (currentGold < 0 || currentEssence < 0 || goldCost < 0 || essenceCost < 0 || upgradesThisRun < 0 || upgradesToday < 0 || goldSpentToday < 0)
            return Deny("flower-upgrade-input-invalid");
        if (goldCost > currentGold) return Deny("flower-upgrade-gold-insufficient");
        if (essenceCost > currentEssence) return Deny("flower-upgrade-essence-insufficient");
        var projectedGold = currentGold - goldCost;
        var projectedEssence = currentEssence - essenceCost;
        if (projectedGold < settings.MinGold) return Deny("flower-upgrade-gold-reserve", projectedGold, projectedEssence);
        if (projectedEssence < settings.MinEssence) return Deny("flower-upgrade-essence-reserve", projectedGold, projectedEssence);
        if (upgradesThisRun >= settings.MaxPerRun) return Deny("flower-upgrade-per-run-limit", projectedGold, projectedEssence);
        if (upgradesToday >= settings.MaxPerDay) return Deny("flower-upgrade-per-day-limit", projectedGold, projectedEssence);
        long dailyAfter;
        try { dailyAfter = checked(goldSpentToday + goldCost); }
        catch (OverflowException) { return Deny("flower-upgrade-daily-gold-overflow", projectedGold, projectedEssence); }
        if (dailyAfter > settings.MaxGoldPerDay) return Deny("flower-upgrade-daily-gold-limit", projectedGold, projectedEssence, dailyAfter);
        return new(true, "flower-upgrade-spending-preconditions-pass", projectedGold, projectedEssence, dailyAfter);
    }

    /// <summary>Explicit cooldown precheck before the partial spending gate; no state is mutated.</summary>
    public static FlowerUpgradeSpendingDecision EvaluateWithCooldown(
        string? rawMode, FlowerUpgradeGuardSettings? settings, long currentGold, long currentEssence,
        long goldCost, long essenceCost, int upgradesThisRun, int upgradesToday, long goldSpentToday,
        FlowerUpgradeRejectionCooldown? cooldown, long nowUnixMs)
    {
        if (cooldown is not null && cooldown.IsBlocked(nowUnixMs))
            return Deny("flower-upgrade-rejection-cooldown");
        return Evaluate(rawMode, settings, currentGold, currentEssence, goldCost, essenceCost,
            upgradesThisRun, upgradesToday, goldSpentToday);
    }

    private static FlowerUpgradeSpendingDecision Deny(string reason, long? projectedGold = null, long? projectedEssence = null, long? dailyAfter = null) =>
        new(false, reason, projectedGold, projectedEssence, dailyAfter);
}
