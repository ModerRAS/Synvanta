using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeSpendingGateTests
{
    private static FlowerUpgradeSpendingDecision Eval(string mode = "guard", FlowerUpgradeGuardSettings? s = null,
        long gold = 20_000, long essence = 20, long goldCost = 5_000, long essenceCost = 5,
        int thisRun = 0, int today = 0, long spentToday = 0) =>
        FlowerUpgradeSpendingGate.Evaluate(mode, s, gold, essence, goldCost, essenceCost, thisRun, today, spentToday);

    [Fact]
    public void Only_exact_guard_enables_gate_legacy_unknown_and_empty_stay_closed()
    {
        Assert.Equal(FlowerUpgradeMode.Guard, FlowerUpgradeSpendingGate.ParseMode("guard"));
        foreach (var raw in new string?[] { null, "", "0", "legacy", "GUARD", "enabled" })
        {
            Assert.Equal(FlowerUpgradeMode.Disabled, FlowerUpgradeSpendingGate.ParseMode(raw));
            Assert.Equal("flower-upgrade-guard-disabled", Eval(mode: raw!).Reason);
        }
        var defaults = FlowerUpgradeGuardSettings.Default;
        Assert.True(defaults.IsValid);
        Assert.Equal(10_000, defaults.MinGold);
        Assert.Equal(10, defaults.MinEssence);
        Assert.Equal(1, defaults.MaxPerRun);
        Assert.Equal(1, defaults.MaxPerDay);
        Assert.Equal(10_000, defaults.MaxGoldPerDay);
        Assert.Equal(3, defaults.MaxPaybackDays);
        Assert.Equal(720, defaults.WaterDropsPerDay);
        Assert.Equal(0.45m, defaults.SellPriceRate);
        Assert.Equal(300_000, defaults.RejectionCooldownMilliseconds);
    }

    [Fact]
    public void Guard_allows_only_after_projected_gold_essence_and_daily_budget_stay_in_bounds()
    {
        var allowed = Eval();
        Assert.True(allowed.Allowed);
        Assert.Equal("flower-upgrade-spending-preconditions-pass", allowed.Reason);
        Assert.Equal(15_000, allowed.ProjectedGold);
        Assert.Equal(15, allowed.ProjectedEssence);
        Assert.Equal(5_000, allowed.DailyGoldAfter);
        var boundary = Eval(gold: 15_000, essence: 15, spentToday: 5_000);
        Assert.True(boundary.Allowed);
        Assert.Equal(10_000, boundary.ProjectedGold);
        Assert.Equal(10, boundary.ProjectedEssence);
    }

    [Fact]
    public void Reserve_and_quota_denials_are_explicit_and_do_not_mutate_resources()
    {
        Assert.Equal("flower-upgrade-gold-insufficient", Eval(gold: 4_999).Reason);
        Assert.Equal("flower-upgrade-essence-insufficient", Eval(essence: 4).Reason);
        var goldReserve = Eval(gold: 14_999);
        Assert.Equal("flower-upgrade-gold-reserve", goldReserve.Reason);
        Assert.Equal(9_999, goldReserve.ProjectedGold);
        var essenceReserve = Eval(essence: 14);
        Assert.Equal("flower-upgrade-essence-reserve", essenceReserve.Reason);
        Assert.Equal(9, essenceReserve.ProjectedEssence);
        Assert.Equal("flower-upgrade-per-run-limit", Eval(thisRun: 1).Reason);
        Assert.Equal("flower-upgrade-per-day-limit", Eval(today: 1).Reason);
        Assert.Equal("flower-upgrade-daily-gold-limit", Eval(spentToday: 5_001).Reason);
        Assert.True(Eval(spentToday: 5_000).Allowed);
        Assert.Equal(10_000, Eval(spentToday: 5_000).DailyGoldAfter);
    }

    [Fact]
    public void Invalid_settings_negative_inputs_and_daily_overflow_fail_closed()
    {
        Assert.Equal("flower-upgrade-settings-invalid", Eval(s: FlowerUpgradeGuardSettings.Default with { MaxPerRun = 0 }).Reason);
        Assert.Equal("flower-upgrade-settings-invalid", Eval(s: FlowerUpgradeGuardSettings.Default with { SellPriceRate = 0m }).Reason);
        Assert.Equal("flower-upgrade-settings-invalid", Eval(s: FlowerUpgradeGuardSettings.Default with { RejectionCooldownMilliseconds = -1 }).Reason);
        Assert.Equal("flower-upgrade-input-invalid", Eval(gold: -1).Reason);
        Assert.Equal("flower-upgrade-input-invalid", Eval(goldCost: -1).Reason);
        Assert.Equal("flower-upgrade-input-invalid", Eval(thisRun: -1).Reason);
        Assert.Equal("flower-upgrade-daily-gold-overflow", Eval(spentToday: long.MaxValue, goldCost: 1).Reason);
        var defaults = FlowerUpgradeGuardSettings.Default;
        Assert.Equal(10_000, defaults.MinGold);
    }
}
