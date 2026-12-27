using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeInventoryTests
{
    private static FlowerUpgradeInventoryReport Read(string json, params long[] ids) => FlowerUpgradeInventoryReader.Read(JsonNode.Parse(json), ids);

    [Fact]
    public void Reads_direct_gold_and_requested_bag_counts_with_explicit_zero_and_unknown_missing()
    {
        var report = Read("""{"$usrTot":{"data":{"gld":12345,"bag":{"22001":2,"22002":0.0}}}}""", 22002, 22001, 22001, 22003);
        Assert.True(report.GoldKnown); Assert.Equal(12345, report.Gold); Assert.Equal("$usrTot.data.gld", report.GoldSourcePath); Assert.Null(report.GoldError);
        Assert.True(report.BagKnown); Assert.Equal("$usrTot.data.bag", report.BagSourcePath); Assert.Null(report.BagError); Assert.Null(report.RequestError);
        Assert.Equal(2, report.ItemCounts[22001]); Assert.Equal(0, report.ItemCounts[22002]); Assert.False(report.ItemCounts.ContainsKey(22003));
        Assert.Equal([22003], report.UnresolvedItemIds);
    }

    [Fact]
    public void Missing_direct_gold_falls_back_only_to_explicit_bag_item11_and_supports_strict_user_container_fallbacks()
    {
        var bag = Read("""{"$usrTot":{"data":{"bag":{"11":777,"22001":5}}}}""", 22001);
        Assert.True(bag.GoldKnown); Assert.Equal(777, bag.Gold); Assert.Equal("$usrTot.data.bag[11]", bag.GoldSourcePath); Assert.Equal(777, bag.ItemCounts[11]);
        var usr = Read("""{"$usrTot":{"usr":{"gld":100,"itemMap":{"22001":4}}}}""", 22001);
        Assert.True(usr.GoldKnown); Assert.Equal(100, usr.Gold); Assert.Equal("$usrTot.usr.gld", usr.GoldSourcePath); Assert.Equal("$usrTot.usr.itemMap", usr.BagSourcePath); Assert.Equal(4, usr.ItemCounts[22001]);
        var directUsrTot = Read("""{"$usrTot":{"gld":50,"bag":{"22001":4}}}""", 22001);
        Assert.True(directUsrTot.GoldKnown); Assert.Equal("$usrTot.gld", directUsrTot.GoldSourcePath); Assert.Equal("$usrTot.bag", directUsrTot.BagSourcePath); Assert.Equal(4, directUsrTot.ItemCounts[22001]);
        var nullData = Read("""{"$usrTot":{"data":null,"usr":{"gld":10},"bag":{"22001":1}}}""", 22001);
        Assert.Equal("$usrTot.usr.gld", nullData.GoldSourcePath); Assert.Equal(1, nullData.ItemCounts[22001]);
    }

    [Theory]
    [InlineData("""{"$usrTot":{"data":{"gld":-1,"bag":{"11":999,"22001":2}}}}""")]
    [InlineData("""{"$usrTot":{"data":{"gld":1.5,"bag":{"11":999,"22001":2}}}}""")]
    [InlineData("""{"$usrTot":{"data":{"gld":"10","bag":{"11":999,"22001":2}}}}""")]
    [InlineData("""{"$usrTot":{"data":{"gld":true,"bag":{"11":999,"22001":2}}}}""")]
    public void Invalid_present_direct_gold_never_falls_back_to_bag11(string json)
    {
        var report = Read(json, 22001);
        Assert.False(report.GoldKnown); Assert.Null(report.Gold); Assert.Null(report.GoldSourcePath); Assert.Equal("flower-upgrade-gold-invalid", report.GoldError);
        Assert.Equal(2, report.ItemCounts[22001]);
    }

    [Fact]
    public void Null_or_absent_direct_gold_can_fallback_but_missing_or_invalid_bag_item11_is_unknown_not_zero()
    {
        var nullDirect = Read("""{"$usrTot":{"data":{"gld":null,"bag":{"11":100,"22001":2}}}}""", 22001);
        Assert.True(nullDirect.GoldKnown); Assert.Equal(100, nullDirect.Gold); Assert.Equal("$usrTot.data.bag[11]", nullDirect.GoldSourcePath);
        var missing = Read("""{"$usrTot":{"data":{"bag":{"22001":2}}}}""", 22001);
        Assert.False(missing.GoldKnown); Assert.Null(missing.Gold); Assert.Equal("flower-upgrade-gold-unresolved", missing.GoldError); Assert.Equal(2, missing.ItemCounts[22001]);
        var bad = Read("""{"$usrTot":{"data":{"bag":{"11":-1,"22001":2}}}}""", 22001);
        Assert.False(bad.GoldKnown); Assert.Equal("flower-upgrade-gold-unresolved", bad.GoldError);
    }

    [Fact]
    public void Bag_priority_is_bag_before_itemMap_and_malformed_selected_bag_never_falls_back_to_other_sources()
    {
        var emptyBagWins = Read("""{"$usrTot":{"data":{"gld":10,"bag":{},"itemMap":{"22001":5}},"bag":{"22001":9}}}""", 22001);
        Assert.True(emptyBagWins.BagKnown); Assert.Equal("$usrTot.data.bag", emptyBagWins.BagSourcePath); Assert.Empty(emptyBagWins.ItemCounts); Assert.Equal([22001], emptyBagWins.UnresolvedItemIds);
        var malformed = Read("""{"$usrTot":{"data":{"gld":10,"bag":[],"itemMap":{"22001":5}},"bag":{"22001":9}}}""", 22001);
        Assert.True(malformed.GoldKnown); Assert.Equal(10, malformed.Gold); Assert.False(malformed.BagKnown); Assert.Null(malformed.BagSourcePath); Assert.Equal("flower-upgrade-bag-shape-invalid", malformed.BagError);
        Assert.Empty(malformed.ItemCounts); Assert.Equal([22001], malformed.UnresolvedItemIds); Assert.Null(malformed.RequestError);
        var noBag = Read("""{"$usrTot":{"data":{"gld":10}}}""", 22001);
        Assert.True(noBag.GoldKnown); Assert.False(noBag.BagKnown); Assert.Equal("flower-upgrade-bag-unavailable", noBag.BagError); Assert.Equal([22001], noBag.UnresolvedItemIds);
        var fallback = Read("""{"$usrTot":{"itemMap":{"22001":6}}}""", 22001);
        Assert.True(fallback.BagKnown); Assert.Equal("$usrTot.itemMap", fallback.BagSourcePath); Assert.Equal(6, fallback.ItemCounts[22001]);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("\"2\"")]
    [InlineData("null")]
    [InlineData("true")]
    public void Bad_or_null_item_value_is_unknown_and_never_coerced_to_zero(string value)
    {
        var json = "{\"$usrTot\":{\"data\":{\"gld\":1,\"bag\":{\"22001\":" + value + "}}}}";
        var report = Read(json, 22001);
        Assert.Empty(report.ItemCounts); Assert.Equal([22001], report.UnresolvedItemIds);
    }

    [Fact]
    public void Invalid_requested_ids_or_missing_invalid_user_container_fails_closed_with_all_unknown()
    {
        var zero = Read("""{"$usrTot":{"data":{"gld":1,"bag":{"22001":1}}}}""", 0);
        Assert.Equal("flower-upgrade-item-id-invalid", zero.RequestError); Assert.False(zero.GoldKnown); Assert.False(zero.BagKnown); Assert.Empty(zero.ItemCounts); Assert.Contains(0, zero.UnresolvedItemIds);
        var missing = FlowerUpgradeInventoryReader.Read(null, [22001]);
        Assert.Equal("flower-upgrade-user-container-unavailable", missing.RequestError); Assert.False(missing.GoldKnown); Assert.False(missing.BagKnown); Assert.Empty(missing.ItemCounts); Assert.Equal([22001], missing.UnresolvedItemIds);
        var badData = Read("""{"$usrTot":{"data":[],"usr":{"gld":1,"bag":{"22001":1}}}}""", 22001);
        Assert.Equal("flower-upgrade-user-container-invalid", badData.RequestError); Assert.False(badData.GoldKnown); Assert.Empty(badData.ItemCounts);
    }
}
