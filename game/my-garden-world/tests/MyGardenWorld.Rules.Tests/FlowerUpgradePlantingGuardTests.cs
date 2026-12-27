using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradePlantingGuardTests
{
    private static FlowerUpgradePlantingGuardReport Check(string json, long level = 1, long flowerId = 23001) =>
        FlowerUpgradePlantingGuard.Evaluate(JsonNode.Parse(json), flowerId, level);
    private const string StockOne = """{"$usrTot":{"data":{"bag":{"23001":1}}}}""";
    private const string StockZero = """{"$usrTot":{"data":{"bag":{"23001":0}}}}""";
    private const string PlantedTarget = ""","$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":1,"flowerId":23001}}}}}""";

    [Fact]
    public void Level_one_requires_explicit_positive_seed_stock_even_if_the_flower_is_already_planted()
    {
        var pass = Check(StockOne);
        Assert.True(pass.Passed); Assert.Equal("flower-upgrade-planting-stock-preconditions-pass", pass.Reason); Assert.True(pass.StockKnown); Assert.Equal(1, pass.StockCount); Assert.True(pass.EnoughStock);
        var zero = Check(StockZero[..^1] + PlantedTarget);
        Assert.False(zero.Passed); Assert.Equal("flower-upgrade-stock-insufficient", zero.Reason); Assert.Equal(0, zero.StockCount); Assert.False(zero.EnoughStock); Assert.True(zero.PlantedKnown); Assert.True(zero.Planted);
        var missing = Check("""{"$usrTot":{"data":{"bag":{}}}}""");
        Assert.False(missing.Passed); Assert.Equal("flower-upgrade-stock-unknown", missing.Reason); Assert.False(missing.StockKnown); Assert.Null(missing.StockCount);
        var badBag = Check("""{"$usrTot":{"data":{"bag":[]}}}""");
        Assert.False(badBag.Passed); Assert.Equal("flower-upgrade-stock-unknown", badBag.Reason); Assert.False(badBag.StockKnown);
    }

    [Fact]
    public void Higher_levels_accept_positive_stock_or_known_planted_target_and_fail_closed_on_unknown_land()
    {
        var planted = Check(StockZero[..^1] + PlantedTarget, level: 2);
        Assert.True(planted.Passed); Assert.True(planted.PlantedKnown); Assert.True(planted.Planted); Assert.False(planted.EnoughStock); Assert.Equal(0, planted.StockCount);
        var plantedWithoutBag = Check("""{"$usrTot":{"data":{}},"$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":2,"flwId":23001}}}}}""", level: 3);
        Assert.True(plantedWithoutBag.Passed); Assert.False(plantedWithoutBag.StockKnown); Assert.True(plantedWithoutBag.Planted);
        var stockWins = Check(StockOne[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":1}}}}}""", level: 2);
        Assert.True(stockWins.Passed); Assert.True(stockWins.EnoughStock); Assert.False(stockWins.PlantedKnown);
        var other = Check(StockZero[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":1,"flowerId":23002}}}}}""", level: 2);
        Assert.False(other.Passed); Assert.Equal("flower-upgrade-stock-insufficient", other.Reason); Assert.True(other.PlantedKnown); Assert.False(other.Planted);
        var empty = Check(StockZero[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{}}}}""", level: 2);
        Assert.False(empty.Passed); Assert.Equal("flower-upgrade-stock-insufficient", empty.Reason); Assert.True(empty.PlantedKnown);
        foreach (var missing in new[] { """{"$usrTot":{"data":{"bag":{"23001":0}}}}""", """{"$usrTot":{"data":{"bag":{"23001":0}}},"$usrLandTot":{}}""", """{"$usrTot":{"data":{"bag":{"23001":0}}},"$usrLandTot":{"usrLand":{"landMap":[]}}}""" })
        {
            var unknown = Check(missing, level: 2); Assert.False(unknown.Passed); Assert.Equal("flower-upgrade-planted-state-unknown", unknown.Reason); Assert.False(unknown.PlantedKnown);
        }
    }

    [Theory]
    [InlineData("""{"state":1}""")]
    [InlineData("""{"state":1,"flowerId":0}""")]
    [InlineData("""{"state":1,"flowerId":23001.5}""")]
    [InlineData("""{"state":1.5,"flowerId":23001}""")]
    [InlineData("""{"state":"1","flowerId":23001}""")]
    [InlineData("""{"state":-1,"flowerId":23001}""")]
    [InlineData("""[]""")]
    public void Active_or_malformed_land_rows_never_get_treated_as_not_planted(string row)
    {
        var json = StockZero[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{"own1":""" + row + """}}}}""";
        var report = Check(json, level: 2);
        Assert.False(report.Passed); Assert.Equal("flower-upgrade-planted-state-unknown", report.Reason); Assert.False(report.PlantedKnown);
    }

    [Fact]
    public void Inactive_or_missing_state_rows_are_ignored_and_alias_precedence_is_exact()
    {
        var inactive = Check(StockZero[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":0},"own2":{},"own3":{"state":1,"flowerId":23002,"flwId":23001}}}}}""", level: 2);
        Assert.False(inactive.Passed); Assert.Equal("flower-upgrade-stock-insufficient", inactive.Reason); Assert.True(inactive.PlantedKnown); Assert.False(inactive.Planted);
        var alias = Check(StockZero[..^1] + ""","$usrLandTot":{"usrLand":{"landMap":{"own1":{"state":3,"iid":23001}}}}}""", level: 2);
        Assert.True(alias.Passed); Assert.True(alias.Planted);
        foreach (var level in new[] { 0L, -1L }) Assert.Equal("flower-upgrade-input-invalid", Check(StockOne, level).Reason);
        Assert.Equal("flower-upgrade-input-invalid", Check(StockOne, 1, 0).Reason);
    }
}
