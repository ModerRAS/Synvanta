using System.Globalization;
using System.Numerics;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Pure per-drop yield and dual-basis nominal payback preconditions; no stock/planted/balance/ledger checks.</summary>
public sealed record FlowerUpgradePaybackReport(
    bool Passed,
    string Reason,
    long? SellPrice,
    decimal? CurrentPerDropNet,
    decimal? NextPerDropNet,
    decimal? SinglePlotNetFlowerDeltaPerDay,
    decimal? WaterNetFlowerDeltaPerDay,
    decimal? SinglePlotPaybackDays,
    decimal? WaterPaybackDays);

public static class FlowerUpgradePaybackGuard
{
    private readonly record struct Ratio(BigInteger Numerator, BigInteger Denominator)
    {
        public bool IsPositive => Numerator > 0;
        public decimal ToDecimal() { try { return (decimal)Numerator / (decimal)Denominator; } catch (OverflowException) { return decimal.MaxValue; } }
    }

    public static FlowerUpgradePaybackReport Evaluate(FlowerUpgradeProductionConfig? production, FlowerUpgradeCostConfig? costs,
        long flowerId, int currentLevel, FlowerUpgradeGuardSettings? settings)
    {
        settings ??= FlowerUpgradeGuardSettings.Default;
        if (!settings.IsValid) return Deny("flower-upgrade-settings-invalid");
        if (production is null || !production.Available) return Deny("flower-upgrade-production-config-unavailable");
        if (costs is null || !costs.Available || costs.MaxLevel != production.MaxLevel) return Deny("flower-upgrade-cost-unavailable");
        if (flowerId <= 0 || currentLevel < 1 || currentLevel >= production.MaxLevel) return Deny("flower-upgrade-production-level-missing");
        if (!costs.TryGetUpgradeCost(flowerId, currentLevel, out var cost) || cost is null) return Deny("flower-upgrade-cost-unavailable");
        if (!production.TryGetLevel(flowerId, currentLevel, out var current) || current is null
            || !production.TryGetLevel(flowerId, currentLevel + 1, out var next) || next is null)
            return Deny("flower-upgrade-production-level-missing");
        if (!production.TryGetBaseGold(flowerId, out var baseGold) || baseGold <= 0) return Deny("flower-upgrade-base-gold-missing");

        var curPerDrop = (BigInteger)current.CropGets * current.FrequencyCount - 1;
        var nextPerDrop = (BigInteger)next.CropGets * next.FrequencyCount - 1;
        decimal curDec, nextDec;
        try { curDec = (decimal)curPerDrop; nextDec = (decimal)nextPerDrop; } catch (OverflowException) { return Deny("flower-upgrade-payback-metric-overflow"); }
        if (nextPerDrop <= curPerDrop) return Deny("flower-upgrade-no-yield-increment", cur: curDec, next: nextDec);
        var curDen = (BigInteger)current.CycleSeconds * current.FrequencyCount;
        var nextDen = (BigInteger)next.CycleSeconds * next.FrequencyCount;
        var singleDelta = new Ratio(86400 * (nextPerDrop * curDen - curPerDrop * nextDen), curDen * nextDen);
        var waterDelta = new Ratio((BigInteger)settings.WaterDropsPerDay * (nextPerDrop - curPerDrop), BigInteger.One);
        decimal sellPrice;
        try { sellPrice = decimal.Ceiling(baseGold * settings.SellPriceRate); }
        catch (OverflowException) { return Deny("flower-upgrade-payback-metric-overflow"); }
        if (sellPrice <= 0 || !singleDelta.IsPositive || !waterDelta.IsPositive)
            return Deny("flower-upgrade-payback-unavailable", (long?)sellPrice, curDec, nextDec, singleDelta, waterDelta);
        var sellPriceInteger = new BigInteger(sellPrice);
        var maxCostForSingle = singleDelta.Numerator * sellPriceInteger * settings.MaxPaybackDays;
        var maxCostForWater = waterDelta.Numerator * sellPriceInteger * settings.MaxPaybackDays;
        var costNumerator = new BigInteger(cost.GoldCost) * singleDelta.Denominator;
        var singleOk = costNumerator <= maxCostForSingle * singleDelta.Denominator;
        var waterOk = new BigInteger(cost.GoldCost) <= maxCostForWater;
        var singleDays = new Ratio(new BigInteger(cost.GoldCost) * singleDelta.Denominator, singleDelta.Numerator * sellPriceInteger).ToDecimal();
        var waterDays = new Ratio(new BigInteger(cost.GoldCost), waterDelta.Numerator * sellPriceInteger).ToDecimal();
        if (!singleOk || !waterOk)
            return new(false, "flower-upgrade-payback-too-slow", (long)sellPrice, curDec, nextDec, singleDelta.ToDecimal(), waterDelta.ToDecimal(), singleDays, waterDays);
        return new(true, "flower-upgrade-payback-preconditions-pass", (long)sellPrice, curDec, nextDec, singleDelta.ToDecimal(), waterDelta.ToDecimal(), singleDays, waterDays);
    }

    private static FlowerUpgradePaybackReport Deny(string reason, long? sellPrice = null, decimal? cur = null, decimal? next = null,
        Ratio? single = null, Ratio? water = null) =>
        new(false, reason, sellPrice, cur, next, single?.ToDecimal(), water?.ToDecimal(), null, null);
}
