using System.Text.Json.Nodes;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopBoardReaderTests
{
    private static MaterialShopStaticConfig Config() => MaterialShopConfigReader.Create([
        JsonNode.Parse("""{"id":-1,"$frTimes":3,"$autoRefreshCd":9000}""")!.AsObject(),
        JsonNode.Parse("""{"id":10001,"items":[[1401,1]],"costs":[11,3200],"bLimit":["1"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
        JsonNode.Parse("""{"id":10002,"items":[[1402,1]],"costs":[11,4200],"bLimit":["1"],"sort":2,"unlock_lvl":1}""")!.AsObject(),
        JsonNode.Parse("""{"id":10003,"items":[[1403,1]],"costs":[11,5000],"bLimit":["1"],"sort":3,"unlock_lvl":1}""")!.AsObject(),
    ]);

    [Fact]
    public void Reads_visible_costs_and_bought_record_to_feed_strict_purchase_preflight()
    {
        var sync = JsonNode.Parse("""
            {"shopCultivate":{"mrCount":2,"infoMap":{"10001":[11,3200],"10002":[11,4200],"10003":[[11,5000]]},"bRecord":{"10002":1}}}
            """)!;
        var board = MaterialShopBoardReader.Read(sync, Config());
        Assert.True(board.LedgerKnown);
        Assert.Null(board.Error);
        Assert.Equal(2, board.MrCount);
        Assert.Empty(board.Issues);
        Assert.Equal([true, false, true], board.Rows.Select(static row => row.CanBuy));
        Assert.Equal([10001L, 10002L, 10003L], board.Rows.Select(static row => row.ShopId));
        Assert.Equal(5000, board.Rows[2].PriceNum);

        var plan = MaterialShopPurchasePlanner.Plan(board.Rows, 10_000, enabled: true);
        Assert.Equal([(10001L, 3200L), (10003L, 5000L)], plan.PlannedRows.Select(static row => (row.ShopId, row.PriceNum)));
        Assert.Equal(8200, plan.PlannedGoldCost);
        Assert.Equal(1800, plan.RemainingGold);
        Assert.Equal("material-shop-row-can-buy-false", Assert.Single(plan.SkippedRows).Reason);
    }

    [Fact]
    public void Missing_or_malformed_board_maps_fail_closed_but_bad_individual_rows_are_isolated()
    {
        var config = Config();
        JsonNode?[] invalid =
        [
            null, new JsonArray(), new JsonObject(),
            JsonNode.Parse("""{"shopCultivate":[]}"""),
            JsonNode.Parse("""{"shopCultivate":{}}"""),
            JsonNode.Parse("""{"shopCultivate":{"infoMap":{},"bRecord":[]}}"""),
            JsonNode.Parse("""{"shopCultivate":{"infoMap":{},"bRecord":{}}}""".Replace("{}","[]")),
        ];
        foreach (var sync in invalid.Take(6))
        {
            var result = MaterialShopBoardReader.Read(sync, config);
            Assert.False(result.LedgerKnown);
            Assert.NotNull(result.Error);
            Assert.Empty(result.Rows);
            Assert.Null(result.MrCount);
        }
        Assert.False(MaterialShopBoardReader.Read(invalid[6], config).LedgerKnown);
        Assert.False(MaterialShopBoardReader.Read(new JsonObject(), MaterialShopStaticConfig.Invalid(string.Empty)).LedgerKnown);

        var mixed = JsonNode.Parse("""
            {"shopCultivate":{"mrCount":-1,"infoMap":{"10001":"bad","10002":["bad",4200],"10003":[11,5000],"99999":[11,1],"x":[11,1]},"bRecord":{"10003":-1}}}
            """)!;
        var partial = MaterialShopBoardReader.Read(mixed, config);
        Assert.True(partial.LedgerKnown);
        Assert.Null(partial.MrCount);
        Assert.Empty(partial.Rows);
        Assert.Contains("material-shop-mr-count-invalid", partial.Issues);
        Assert.Contains("material-shop-board-row-cost-invalid:10001", partial.Issues);
        Assert.Contains("material-shop-board-row-cost-invalid:10002", partial.Issues);
        Assert.Contains("material-shop-board-row-bought-invalid:10003", partial.Issues);
        Assert.Contains("material-shop-board-row-config-missing:99999", partial.Issues);
        Assert.Contains("material-shop-board-row-id-invalid", partial.Issues);
    }

    [Fact]
    public void Board_uses_explicit_costs_never_static_price_fallback_and_marks_non_gold_or_nonpositive_rows_not_buyable()
    {
        var sync = JsonNode.Parse("""
            {"shopCultivate":{"infoMap":{"10001":[1,3200],"10002":[11,0],"10003":[11,12.5]},"bRecord":{}}}
            """)!;
        var board = MaterialShopBoardReader.Read(sync, Config());
        Assert.True(board.LedgerKnown);
        Assert.Equal([10001L, 10002L], board.Rows.Select(static row => row.ShopId));
        Assert.All(board.Rows, static row => Assert.False(row.CanBuy));
        Assert.Equal(1, board.Rows[0].PriceItemId);
        Assert.Equal(0, board.Rows[1].PriceNum);
        Assert.Contains("material-shop-board-row-cost-invalid:10003", board.Issues);
        Assert.Empty(MaterialShopPurchasePlanner.Plan(board.Rows, 100_000, true).PlannedRows);
    }
}
