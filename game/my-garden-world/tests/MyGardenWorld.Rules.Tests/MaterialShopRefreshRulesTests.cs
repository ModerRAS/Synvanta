using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopRefreshRulesTests
{
    [Fact]
    public void Cost_table_matches_documented_steps_and_rejects_negative_counter()
    {
        int[] expected = [0, 0, 0, 1, 2, 4, 8, 12, 16, 20, 20, 20];
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(MaterialShopRefreshRules.TryNextRefreshCost(i, out var cost));
            Assert.Equal(expected[i], cost);
        }
        Assert.True(MaterialShopRefreshRules.TryNextRefreshCost(long.MaxValue, out var saturated));
        Assert.Equal(20, saturated);
        Assert.False(MaterialShopRefreshRules.TryNextRefreshCost(-1, out _));
    }

    [Fact]
    public void Max_cost_is_finite_non_negative_floored_and_clamped_to_sixteen_with_default_fallback()
    {
        Assert.Equal(4, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(null));
        Assert.Equal(4, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(double.NaN));
        Assert.Equal(4, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(double.PositiveInfinity));
        Assert.Equal(4, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(-1));
        Assert.Equal(0, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(0));
        Assert.Equal(3, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(3.9));
        Assert.Equal(16, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(16));
        Assert.Equal(16, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(999));
        Assert.Equal(16, MaterialShopRefreshRules.HardMaxYuanbaoCost);
        Assert.Equal(16, MaterialShopRefreshRules.MaxRefreshAttemptsPerCycle);
    }

    [Fact]
    public void Quote_requires_enable_window_known_ledger_quota_and_paid_balance_only_when_cost_is_paid()
    {
        var free = MaterialShopRefreshQuotePlanner.Quote(true, true, true, 2, 5, 20, 0);
        Assert.Equal(MaterialShopRefreshQuotePlanner.PhaseEligible, free.Phase);
        Assert.Equal(MaterialShopRefreshQuotePlanner.KindFree, free.Kind);
        Assert.Equal(0, free.NextCost);
        Assert.Equal(3, free.RemainingFreeRefreshes);

        var paid = MaterialShopRefreshQuotePlanner.Quote(true, true, true, 7, 5, 12, 12);
        Assert.Equal(MaterialShopRefreshQuotePlanner.KindPaid, paid.Kind);
        Assert.Equal(12, paid.NextCost);
        Assert.Equal(0, paid.RemainingFreeRefreshes);

        Assert.Equal("material-shop-refresh-disabled", MaterialShopRefreshQuotePlanner.Quote(false, true, true, 0, 5, 10, 0).Reason);
        Assert.Equal("material-shop-refresh-outside-window", MaterialShopRefreshQuotePlanner.Quote(true, false, true, 0, 5, 10, 0).Reason);
        Assert.Equal("material-shop-refresh-ledger-unknown", MaterialShopRefreshQuotePlanner.Quote(true, true, false, 0, 5, 10, 0).Reason);
        Assert.Equal("material-shop-refresh-counter-invalid", MaterialShopRefreshQuotePlanner.Quote(true, true, true, -1, 5, 10, 0).Reason);
        Assert.Equal("material-shop-refresh-quota-unknown", MaterialShopRefreshQuotePlanner.Quote(true, true, true, 0, null, 10, 0).Reason);
        var overLimit = MaterialShopRefreshQuotePlanner.Quote(true, true, true, 6, 5, 4, 100);
        Assert.Equal("material-shop-refresh-cost-over-limit", overLimit.Reason);
        Assert.Equal(8, overLimit.NextCost);
        Assert.Equal("material-shop-refresh-yuanbao-unknown-or-insufficient", MaterialShopRefreshQuotePlanner.Quote(true, true, true, 7, 5, 12, null).Reason);
        Assert.Equal("material-shop-refresh-yuanbao-unknown-or-insufficient", MaterialShopRefreshQuotePlanner.Quote(true, true, true, 7, 5, 12, 11).Reason);
    }
}
