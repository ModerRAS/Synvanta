using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeCostConfigTests
{
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private const string Meta3 = """{"id":-1,"$lvlMax":3}""";
    private static readonly string[] ValidDetails =
    [
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cd":50}""",
    ];

    [Fact]
    public void Reads_exact_per_flower_cost_rows_ignores_legacy_base_and_never_uses_cap_row_as_upgrade()
    {
        var rows = new[] { Row(Meta3), Row("""{"id":23061,"gldCost":2800,"cd":3600}""") }
            .Concat(ValidDetails.Select(Row)).ToArray();
        var config = FlowerUpgradeCostConfigReader.Create(rows);
        Assert.True(config.Available); Assert.Null(config.Error); Assert.Equal(3, config.MaxLevel);
        Assert.Equal(2, config.UpgradeRows.Count);
        Assert.True(config.TryGetUpgradeCost(23001, 1, out var first));
        Assert.Equal(new FlowerUpgradeCostRow(23001, 1, 80, 22001, 1), first);
        Assert.True(config.TryGetUpgradeCost(23001, 2, out var second));
        Assert.Equal(new FlowerUpgradeCostRow(23001, 2, 120, 22001, 2), second);
        Assert.False(config.TryGetUpgradeCost(23001, 3, out var cap)); Assert.Null(cap);
        Assert.False(config.TryGetUpgradeCost(23001, 4, out _)); Assert.False(config.TryGetUpgradeCost(23002, 1, out _));
        Assert.False(config.TryGetUpgradeCost(23061, 1, out _));
    }

    [Fact]
    public void Accepts_integral_double_backed_values_and_orders_rows_by_flower_then_level()
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row("""{"id":-1.0,"$lvlMax":3.0}"""),
            Row("""{"id":2300202.0,"fLvl":2.0,"gldCost":180.0,"lvlUpCost":[22002.0,4.0]}"""),
            Row("""{"id":2300201,"fLvl":1,"gldCost":60,"lvlUpCost":[22002,1]}"""),
            Row("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""")]);
        Assert.True(config.Available);
        Assert.Equal([(23001L, 1), (23002L, 1), (23002L, 2)], config.UpgradeRows.Select(static r => (r.FlowerId, r.CurrentLevel)));
    }

    [Theory]
    [InlineData("""{"id":-1,"$lvlMax":0}""")]
    [InlineData("""{"id":-1,"$lvlMax":100}""")]
    [InlineData("""{"id":-1,"$lvlMax":3.5}""")]
    [InlineData("""{"id":-1}""")]
    [InlineData("""{"id":-1,"$lvlMax":"3"}""")]
    public void Invalid_meta_max_level_fails_closed(string meta)
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row(meta)]);
        Assert.False(config.Available); Assert.Equal("flower-cost-config-max-level-invalid", config.Error);
        Assert.Equal(0, config.MaxLevel); Assert.Empty(config.UpgradeRows); Assert.False(config.TryGetUpgradeCost(23001, 1, out _));
    }

    [Fact]
    public void Missing_duplicate_or_malformed_meta_and_missing_table_fail_closed()
    {
        Assert.Equal("flower-cost-config-meta-missing", FlowerUpgradeCostConfigReader.Create([Row(ValidDetails[0])]).Error);
        Assert.Equal("flower-cost-config-meta-duplicate", FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row(Meta3)]).Error);
        Assert.Equal("flower-cost-config-row-id-invalid", FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row("""{"id":"2300101","fLvl":1}""")]).Error);
        var missing = FlowerUpgradeCostConfigReader.Load(null);
        Assert.False(missing.Available); Assert.Equal("flower-cost-config-table-missing", missing.Error); Assert.Empty(missing.UpgradeRows);
    }

    [Theory]
    [InlineData("""{"id":2300101,"fLvl":2,"gldCost":80,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":0,"gldCost":80,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":4,"gldCost":80,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":1.5,"gldCost":80,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":1,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""")]
    public void Inconsistent_identifier_or_level_fails_closed(string detail)
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row(detail)]);
        Assert.False(config.Available); Assert.Equal("flower-cost-config-level-row-inconsistent", config.Error);
    }

    [Fact]
    public void Duplicate_exact_level_row_fails_closed_even_when_other_rows_are_valid()
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row(ValidDetails[0]), Row(ValidDetails[0])]);
        Assert.False(config.Available); Assert.Equal("flower-cost-config-level-row-duplicate", config.Error); Assert.Empty(config.UpgradeRows);
    }

    [Theory]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":0,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":-1,"lvlUpCost":[22001,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":80}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001]}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[0,1]}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,0]}""")]
    [InlineData("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1.5]}""")]
    [InlineData("""{"id":2300103,"fLvl":3,"gldCost":15,"cd":50}""")]
    [InlineData("""{"id":2300103,"fLvl":3,"gldCost":0,"lvlUpCost":[22001,1]}""")]
    public void Missing_or_invalid_upgrade_cost_or_cap_shape_fails_closed(string detail)
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row(detail)]);
        Assert.False(config.Available); Assert.Empty(config.UpgradeRows);
        Assert.True(config.Error is "flower-cost-config-cost-invalid" or "flower-cost-config-max-row-invalid");
    }

    [Theory]
    [InlineData("""{"id":23061,"gldCost":2800}""")]
    [InlineData("""{"id":23061,"gldCost":2800,"cd":-1}""")]
    [InlineData("""{"id":23061,"gldCost":2800,"cd":3600,"unexpected":1}""")]
    public void Legacy_base_without_detail_marker_is_allowed_only_in_its_exact_read_only_shape(string legacy)
    {
        var config = FlowerUpgradeCostConfigReader.Create([Row(Meta3), Row(legacy)]);
        Assert.False(config.Available); Assert.Equal("flower-cost-config-legacy-base-invalid", config.Error);
        Assert.Empty(config.UpgradeRows);
    }
}
