using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeProductionConfigTests
{
    private static readonly string[] GoldOrIdErrors = ["flower-production-config-gold-invalid", "flower-production-config-flower-id-invalid"];
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private static readonly string[] ValidLevels =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":23061,"gldCost":2800,"cd":3600}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":2,"frequencys":2,"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cropGets":5,"frequencys":5,"cd":50}""",
    ];
    private static readonly string[] ValidFlowers =
    [
        """{"id":-1,"$sellNum":[1,2],"gld":null}""",
        """{"id":23001,"gld":18}""",
        """{"id":23002,"gld":300}""",
    ];

    [Fact]
    public void Reads_all_level_production_metrics_and_positive_flower_base_gold_ignoring_only_negative_one_meta()
    {
        var config = FlowerUpgradeProductionConfigReader.Create(ValidLevels.Select(Row).ToArray(), ValidFlowers.Select(Row).ToArray());
        Assert.True(config.Available); Assert.Null(config.Error); Assert.Equal(3, config.MaxLevel);
        Assert.Equal(3, config.Levels.Count);
        Assert.Equal(new FlowerProductionLevel(23001, 1, 2, 1, 55), config.Levels[0]);
        Assert.Equal(new FlowerProductionLevel(23001, 2, 2, 2, 55), config.Levels[1]);
        Assert.Equal(new FlowerProductionLevel(23001, 3, 5, 5, 50), config.Levels[2]);
        Assert.True(config.TryGetLevel(23001, 1, out var first)); Assert.Equal(2, first!.CropGets);
        Assert.True(config.TryGetLevel(23001, 3, out var cap)); Assert.Equal(50, cap!.CycleSeconds);
        Assert.False(config.TryGetLevel(23001, 4, out var beyond)); Assert.Null(beyond); Assert.False(config.TryGetLevel(999, 1, out _));
        Assert.Equal(2, config.BaseGoldByFlower.Count); Assert.True(config.TryGetBaseGold(23001, out var g1)); Assert.Equal(18, g1);
        Assert.True(config.TryGetBaseGold(23002, out var g2)); Assert.Equal(300, g2); Assert.False(config.BaseGoldByFlower.ContainsKey(-1)); Assert.False(config.TryGetBaseGold(999, out _));
    }

    [Theory]
    [InlineData("\"cropGets\":0,\"frequencys\":1,\"cd\":55")]
    [InlineData("\"cropGets\":-1,\"frequencys\":1,\"cd\":55")]
    [InlineData("\"cropGets\":1.5,\"frequencys\":1,\"cd\":55")]
    [InlineData("\"cropGets\":\"2\",\"frequencys\":1,\"cd\":55")]
    [InlineData("\"frequencys\":1,\"cd\":55")]
    [InlineData("\"cropGets\":2,\"frequencys\":0,\"cd\":55")]
    [InlineData("\"cropGets\":2,\"frequencys\":1,\"cd\":0")]
    [InlineData("\"cropGets\":2,\"frequencys\":1.5,\"cd\":55")]
    public void Bad_missing_nonpositive_or_fractional_production_metric_fails_whole_config(string metrics)
    {
        var rows = ValidLevels.Take(2).Select(Row).Append(Row("{\"id\":2300101,\"fLvl\":1,\"gldCost\":80,\"lvlUpCost\":[22001,1]," + metrics + "}")).ToArray();
        var config = FlowerUpgradeProductionConfigReader.Create(rows, ValidFlowers.Select(Row).ToArray());
        Assert.False(config.Available); Assert.Equal("flower-production-config-metric-invalid", config.Error);
        Assert.Equal(0, config.MaxLevel); Assert.Empty(config.Levels); Assert.Empty(config.BaseGoldByFlower); Assert.False(config.TryGetLevel(23001, 1, out _));
    }

    [Theory]
    [InlineData("""{"id":23003}""")]
    [InlineData("""{"id":23003,"gld":0}""")]
    [InlineData("""{"id":23003,"gld":-18}""")]
    [InlineData("""{"id":23003,"gld":18.5}""")]
    [InlineData("""{"id":23003,"gld":"18"}""")]
    [InlineData("""{"gld":18}""")]
    [InlineData("""{"id":"23003","gld":18}""")]
    [InlineData("""{"id":0,"gld":18}""")]
    [InlineData("""{"id":23001,"gld":19}""")]
    public void Invalid_meta_except_minus_one_or_missing_invalid_positive_flower_gold_fails_whole_config(string flower)
    {
        var config = FlowerUpgradeProductionConfigReader.Create(ValidLevels.Select(Row).ToArray(), ValidFlowers.Select(Row).Append(Row(flower)).ToArray());
        Assert.False(config.Available); Assert.Empty(config.Levels); Assert.Empty(config.BaseGoldByFlower);
        Assert.Contains(config.Error, GoldOrIdErrors);
    }

    [Fact]
    public void Cost_table_shape_is_reused_and_missing_table_reports_fail_closed()
    {
        var badLevel = ValidLevels.Select(Row).ToArray(); badLevel[2].Remove("lvlUpCost");
        var a = FlowerUpgradeProductionConfigReader.Create(badLevel, ValidFlowers.Select(Row).ToArray());
        Assert.False(a.Available); Assert.Equal("flower-cost-config-cost-invalid", a.Error); Assert.Empty(a.Levels);
        var missing = FlowerUpgradeProductionConfigReader.Load(null);
        Assert.False(missing.Available); Assert.Equal("flower-production-config-level-table-missing", missing.Error); Assert.Empty(missing.Levels); Assert.Empty(missing.BaseGoldByFlower);
    }
}
