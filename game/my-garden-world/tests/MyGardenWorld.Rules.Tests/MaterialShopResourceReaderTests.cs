using System.Text.Json.Nodes;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopResourceReaderTests
{
    private static JsonObject Sync(string dataJson) => new()
    {
        ["$usrTot"] = new JsonObject { ["data"] = JsonNode.Parse(dataJson) },
    };

    [Fact]
    public void Reads_explicit_positive_or_zero_gld_dmd_from_canonical_user_data()
    {
        var balances = MaterialShopResourceReader.Read(Sync("""{"gld":7400,"dmd":0}"""));
        Assert.True(balances.GoldKnown);
        Assert.Equal(7400, balances.Gold);
        Assert.Equal("$usrTot.data.gld", balances.GoldSource);
        Assert.True(balances.YuanbaoKnown);
        Assert.Equal(0, balances.Yuanbao);
        Assert.Equal("$usrTot.data.dmd", balances.YuanbaoSource);
        Assert.Empty(balances.Issues);
        Assert.Equal(7400, MaterialShopPurchasePlanner.Plan([], balances.Gold, true).RemainingGold);
        Assert.Equal(MaterialShopRefreshQuotePlanner.KindFree,
            MaterialShopRefreshQuotePlanner.Quote(true, true, true, 0, 3, 4, balances.Yuanbao).Kind);
    }

    [Fact]
    public void Missing_explicit_property_may_use_only_explicit_integer_bag_fallback()
    {
        var balances = MaterialShopResourceReader.Read(Sync("""{"bag":{"11":100,"1":"20"}}"""));
        Assert.True(balances.GoldKnown);
        Assert.Equal(100, balances.Gold);
        Assert.Equal("$usrTot.data.bag[11]", balances.GoldSource);
        Assert.True(balances.YuanbaoKnown);
        Assert.Equal(20, balances.Yuanbao);
        Assert.Equal("$usrTot.data.bag[1]", balances.YuanbaoSource);
        Assert.Empty(balances.Issues);
    }

    [Fact]
    public void Invalid_explicit_balance_never_falls_back_to_bag_and_malformed_missing_data_is_unknown_not_zero()
    {
        var invalidProp = MaterialShopResourceReader.Read(Sync("""{"gld":-1,"dmd":1.5,"bag":{"11":999,"1":999}}"""));
        Assert.False(invalidProp.GoldKnown);
        Assert.Null(invalidProp.Gold);
        Assert.False(invalidProp.YuanbaoKnown);
        Assert.Null(invalidProp.Yuanbao);
        Assert.Contains("material-shop-gold-balance-invalid", invalidProp.Issues);
        Assert.Contains("material-shop-yuanbao-balance-invalid", invalidProp.Issues);

        var missing = MaterialShopResourceReader.Read(Sync("""{"bag":{"11":"-1","1":" 20"}}"""));
        Assert.False(missing.GoldKnown);
        Assert.False(missing.YuanbaoKnown);
        Assert.Contains("material-shop-gold-bag-balance-invalid", missing.Issues);
        Assert.Contains("material-shop-yuanbao-bag-balance-invalid", missing.Issues);

        JsonNode?[] badRoots = [null, new JsonArray(), new JsonObject(), new JsonObject { ["$usrTot"] = new JsonObject() }, new JsonObject { ["$usrTot"] = new JsonObject { ["data"] = new JsonArray() } }];
        foreach (var bad in badRoots)
        {
            var result = MaterialShopResourceReader.Read(bad);
            Assert.False(result.GoldKnown);
            Assert.False(result.YuanbaoKnown);
            Assert.Null(result.Gold);
            Assert.Null(result.Yuanbao);
            Assert.Null(result.GoldSource);
            Assert.Equal("material-shop-user-data-missing", Assert.Single(result.Issues));
        }
    }
}
