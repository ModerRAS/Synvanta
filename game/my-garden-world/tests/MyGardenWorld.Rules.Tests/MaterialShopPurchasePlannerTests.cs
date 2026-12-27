using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopPurchasePlannerTests
{
    private static MaterialShopPurchaseRow Row(long id, long? price = 10, long? currency = 11, bool canBuy = true) => new(id, canBuy, currency, price);

    [Fact]
    public void Default_disabled_and_unknown_gold_never_plan_a_purchase()
    {
        var disabled = MaterialShopPurchasePlanner.Plan([Row(1)], 100, false);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseBlocked, disabled.Phase);
        Assert.Equal("material-shop-purchase-disabled", disabled.Reason);
        Assert.Empty(disabled.PlannedRows);
        Assert.True(disabled.PreflightOnly);
        Assert.False(disabled.WritesSupported);
        Assert.Null(disabled.PlannedGoldCost);

        foreach (var balance in new long?[] { null, -1 })
        {
            var unknown = MaterialShopPurchasePlanner.Plan([Row(1)], balance, true);
            Assert.Equal("material-shop-gold-balance-unknown", unknown.Reason);
            Assert.Empty(unknown.PlannedRows);
        }
        var rowsUnknown = MaterialShopPurchasePlanner.Plan(null, 100, true);
        Assert.Equal("material-shop-rows-unknown", rowsUnknown.Reason);
    }

    [Fact]
    public void Greedy_plan_skips_unaffordable_row_but_continues_with_later_affordable_rows_without_negative_budget()
    {
        var rows = new[]
        {
            Row(1, 30), Row(2, 50), Row(3, 20), Row(4, 0), Row(5, 10, canBuy: false), Row(6, 10), Row(6, 1), Row(7, 10, 12),
        };
        var plan = MaterialShopPurchasePlanner.Plan(rows, 40, true);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseReady, plan.Phase);
        Assert.Null(plan.Reason);
        Assert.Equal([(1L, 30L), (6L, 10L)], plan.PlannedRows.Select(static row => (row.ShopId, row.PriceNum)));
        Assert.Equal(40, plan.PlannedGoldCost);
        Assert.Equal(0, plan.RemainingGold);
        Assert.Equal([(2L, "material-shop-row-insufficient-gold"), (3L, "material-shop-row-insufficient-gold"), (4L, "material-shop-row-price-invalid"),
            (5L, "material-shop-row-can-buy-false"), (6L, "material-shop-row-duplicate"),
            (7L, "material-shop-row-non-gold-or-currency-unknown")], plan.SkippedRows.Select(static row => (row.ShopId!.Value, row.Reason)));
        Assert.False(plan.WritesSupported);
    }

    [Fact]
    public void Invalid_or_missing_price_and_currency_are_rejected_without_consuming_gold_and_no_rows_is_idle()
    {
        var plan = MaterialShopPurchasePlanner.Plan([Row(0), Row(1, null), Row(2, 0), Row(3, -5), Row(4, 5, null), Row(5, 5, 99)], 10, true);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseIdle, plan.Phase);
        Assert.Empty(plan.PlannedRows);
        Assert.Equal(10, plan.RemainingGold);
        Assert.Equal(0, plan.PlannedGoldCost);
        Assert.Equal("material-shop-row-id-invalid", plan.SkippedRows[0].Reason);
        Assert.Equal("material-shop-row-price-invalid", plan.SkippedRows[1].Reason);
        Assert.Equal("material-shop-row-price-invalid", plan.SkippedRows[2].Reason);
        Assert.Equal("material-shop-row-price-invalid", plan.SkippedRows[3].Reason);
        Assert.Equal("material-shop-row-non-gold-or-currency-unknown", plan.SkippedRows[4].Reason);
        Assert.Equal("material-shop-row-non-gold-or-currency-unknown", plan.SkippedRows[5].Reason);
        var empty = MaterialShopPurchasePlanner.Plan([], 0, true);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseIdle, empty.Phase);
        Assert.Empty(empty.PlannedRows);
    }
}
