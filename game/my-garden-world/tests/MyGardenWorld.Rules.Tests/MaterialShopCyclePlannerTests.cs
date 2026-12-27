using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopCyclePlannerTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static MaterialShopStaticConfig Config() => MaterialShopConfigReader.Create([
        JsonNode.Parse("""{"id":-1,"$frTimes":3,"$autoRefreshCd":9000}""")!.AsObject(),
        JsonNode.Parse("""{"id":10001,"items":[[1401,1]],"costs":[11,3200],"bLimit":["1"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
        JsonNode.Parse("""{"id":10002,"items":[[1402,1]],"costs":[11,4200],"bLimit":["1"],"sort":2,"unlock_lvl":1}""")!.AsObject(),
    ]);
    private static JsonObject Sync(string gld = "7400", string dmd = "0") => new()
    {
        ["$usrTot"] = new JsonObject { ["data"] = new JsonObject { ["gld"] = JsonNode.Parse(gld), ["dmd"] = JsonNode.Parse(dmd) } },
        ["shopCultivate"] = JsonNode.Parse("""{"mrCount":0,"infoMap":{"10001":[11,3200],"10002":[11,4200]},"bRecord":{}}""")!.AsObject(),
    };
    private static MaterialShopCyclePolicy Enabled(bool buys = true, bool refresh = true) => new(true, buys, refresh, 4);

    [Fact]
    public void Default_disabled_cycle_does_no_projection_and_exposes_no_candidates()
    {
        var report = MaterialShopCyclePlanner.Preflight(Sync(), Config(), null, Unix("2026-12-27T15:55:00Z"), Utc8);
        Assert.True(report.PreflightOnly);
        Assert.False(report.WritesSupported);
        Assert.Equal(MaterialShopCyclePlanner.PhaseBlocked, report.Phase);
        Assert.Equal(["material-shop-disabled"], report.Reasons);
        Assert.Null(report.Board);
        Assert.Null(report.Purchases);
        Assert.Null(report.Refresh);
        Assert.Equal("material-shop-config-unavailable", MaterialShopCyclePlanner.Preflight(Sync(), MaterialShopStaticConfig.Invalid("bad"), Enabled(), 1, Utc8).Reasons[0]);
    }

    [Fact]
    public void Complete_snapshot_composes_affordable_gold_purchases_and_free_refresh_quote_in_explicit_open_window()
    {
        var report = MaterialShopCyclePlanner.Preflight(Sync(), Config(), Enabled(), Unix("2026-12-27T15:55:00Z"), Utc8);
        Assert.Equal(MaterialShopCyclePlanner.PhaseReady, report.Phase);
        Assert.Empty(report.Reasons);
        Assert.Equal(7400, report.Balances!.Gold);
        Assert.Equal(2, report.Board!.Rows.Count);
        Assert.True(report.Window!.IsOpen);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseReady, report.Purchases!.Phase);
        Assert.Equal([10001L, 10002L], report.Purchases.PlannedRows.Select(static row => row.ShopId));
        Assert.Equal(7400, report.Purchases.PlannedGoldCost);
        Assert.Equal(0, report.Purchases.RemainingGold);
        Assert.Equal(MaterialShopRefreshQuotePlanner.PhaseEligible, report.Refresh!.Phase);
        Assert.Equal(MaterialShopRefreshQuotePlanner.KindFree, report.Refresh.Kind);
        Assert.Equal(3, report.Refresh.RemainingFreeRefreshes);
        Assert.False(report.WritesSupported);
    }

    [Fact]
    public void Invalid_window_invalid_balance_and_disabled_purchase_are_explicitly_reported_without_inventing_candidates()
    {
        var invalidWindow = MaterialShopCyclePlanner.Preflight(Sync(), Config(), Enabled(buys: false), Unix("2026-12-27T15:55:00Z"), Utc8)
            with { };
        Assert.True(invalidWindow.Window!.IsOpen);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseBlocked, invalidWindow.Purchases!.Phase);
        Assert.Equal("material-shop-purchase-disabled", invalidWindow.Purchases.Reason);

        var badBounds = new MaterialShopCyclePolicy(true, false, true, 4, "24:00", "24:00");
        var invalid = MaterialShopCyclePlanner.Preflight(Sync(), Config(), badBounds, Unix("2026-12-27T15:55:00Z"), Utc8);
        Assert.False(invalid.Window!.WindowValid);
        Assert.Equal(MaterialShopRefreshWindowRules.ReasonInvalid, invalid.Refresh!.Reason);
        Assert.Equal(MaterialShopCyclePlanner.PhaseIdle, invalid.Phase);
        Assert.Contains(MaterialShopRefreshWindowRules.ReasonInvalid, invalid.Reasons);

        var badBalance = MaterialShopCyclePlanner.Preflight(Sync("4000", "1"), Config(), new MaterialShopCyclePolicy(true, true, false, 4), Unix("2026-12-27T15:55:00Z"), Utc8);
        Assert.Equal(MaterialShopPurchasePlanner.PhaseReady, badBalance.Purchases!.Phase);
        Assert.Equal([10001L], badBalance.Purchases.PlannedRows.Select(static row => row.ShopId));
        Assert.Equal(800, badBalance.Purchases.RemainingGold);
        Assert.Null(badBalance.Refresh!.Kind);
        Assert.Equal(MaterialShopRefreshQuotePlanner.PhaseBlocked, badBalance.Refresh.Phase);
    }
}
