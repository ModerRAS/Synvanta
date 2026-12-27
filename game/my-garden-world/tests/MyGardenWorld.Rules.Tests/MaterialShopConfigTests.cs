using System.Text.Json.Nodes;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopConfigTests
{
    private static JsonObject Meta(JsonNode? frTimes = null, JsonNode? cd = null) => new()
    {
        ["id"] = -1d,
        ["$frTimes"] = frTimes ?? JsonValue.Create(3d),
        ["$autoRefreshCd"] = cd ?? JsonValue.Create(9000d),
    };

    private static JsonObject Item(long id = 10001, double price = 3200, int limit = 1, int sort = 1, int unlock = 1) =>
        JsonNode.Parse($$"""
            {"id":{{id}},"items":[[1401,1]],"costs":[11,{{price}}],"bLimit":["{{limit}}"],"sort":{{sort}},"unlock_lvl":{{unlock}}}
            """)!.AsObject();

    [Fact]
    public void Reads_meta_costs_limits_and_sorts_reward_rows_strictly()
    {
        var config = MaterialShopConfigReader.Create([Meta(), Item(id: 10002, price: 4200.0, sort: 2, unlock: 5), Item()]);
        Assert.True(config.Available);
        Assert.Null(config.Error);
        Assert.Equal(3, config.FreeRefreshTimes);
        Assert.Equal(9000, config.AutoRefreshSeconds);
        Assert.Equal([10001L, 10002L], config.Rows.Select(static row => row.ShopId));
        var first = config.Rows[0];
        Assert.Equal(1401, first.RewardItemId);
        Assert.Equal(1, first.RewardCount);
        Assert.Equal(11, first.PriceItemId);
        Assert.Equal(3200, first.BasePriceNum);
        Assert.Equal(1, first.LimitNum);
        Assert.Equal(1, first.UnlockLevel);
        Assert.Equal(1, first.Sort);
        Assert.Equal(4200, config.Rows[1].BasePriceNum);
        Assert.Equal(5, config.Rows[1].UnlockLevel);
    }

    [Fact]
    public void Missing_or_invalid_meta_never_invents_a_free_quota_or_refresh_interval()
    {
        var noMeta = MaterialShopConfigReader.Create([Item()]);
        Assert.False(noMeta.Available);
        Assert.Equal("material-shop-config-meta-missing", noMeta.Error);
        Assert.Null(noMeta.FreeRefreshTimes);
        foreach (var invalid in new[] { Meta(frTimes: -1d), Meta(frTimes: 3.5), Meta(frTimes: "3"), Meta(cd: -1d), Meta(cd: "9000") })
        {
            var result = MaterialShopConfigReader.Create([invalid, Item()]);
            Assert.False(result.Available);
            Assert.Equal("material-shop-config-meta-invalid", result.Error);
            Assert.Null(result.FreeRefreshTimes);
            Assert.Equal(0, result.AutoRefreshSeconds);
        }
        Assert.False(MaterialShopConfigReader.Create([Meta(), Meta()]).Available);
        Assert.False(MaterialShopConfigReader.Load(null).Available);
        Assert.Equal("material-shop-config-table-missing", MaterialShopConfigReader.Load(null).Error);
    }

    [Fact]
    public void Malformed_reward_cost_limit_or_duplicate_shop_ids_reject_the_catalog_without_fallbacks()
    {
        JsonObject[] invalid =
        [
            Item(price: 0), Item(price: -1), Item(limit: -1), Item(id: 0),
            JsonNode.Parse("""{"id":1,"items":[],"costs":[11,1],"bLimit":["1"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
            JsonNode.Parse("""{"id":1,"items":[[1,0]],"costs":[11,1],"bLimit":["1"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
            JsonNode.Parse("""{"id":1,"items":[[1,1]],"costs":[11,1],"bLimit":[],"sort":1,"unlock_lvl":1}""")!.AsObject(),
            JsonNode.Parse("""{"id":1,"items":[[1,1]],"costs":[11,1],"bLimit":["x"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
            JsonNode.Parse("""{"id":1,"items":[[1,1]],"costs":[11,1],"bLimit":["1"],"sort":-1,"unlock_lvl":1}""")!.AsObject(),
        ];
        foreach (var row in invalid)
        {
            var result = MaterialShopConfigReader.Create([Meta(), row]);
            Assert.False(result.Available);
            Assert.True(result.Error is "material-shop-config-item-invalid" or "material-shop-config-row-id-invalid");
            Assert.Empty(result.Rows);
        }
        var duplicate = MaterialShopConfigReader.Create([Meta(), Item(), Item()]);
        Assert.False(duplicate.Available);
        Assert.Equal("material-shop-config-row-id-invalid", duplicate.Error);
    }
}
