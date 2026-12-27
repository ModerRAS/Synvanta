using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterConfigTests
{
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private const string ValidMeta = """{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[11,14],[17,21]],"$bucketCreateCd":30}""";

    [Fact]
    public void Create_reads_explicit_meta_schedule_and_reward_and_ignores_unrelated_rows()
    {
        var config = FreeWaterConfigReader.Create([Row(ValidMeta), Row("""{"id":12,"unused":"other"}""")]);
        Assert.True(config.Available); Assert.Null(config.Error);
        Assert.Equal([new FreeWaterWindow(11, 14), new FreeWaterWindow(17, 21)], config.Windows);
        Assert.Equal(7, config.RewardItemId); Assert.Equal(30, config.RewardCount);
        var doubleBacked = Row("""{"id":-1.0,"$freeWaterNum":[7.0,30.0],"$freeWaterTime":[[11.0,14.0],[17.0,21.0]]}""");
        Assert.True(FreeWaterConfigReader.Create([doubleBacked]).Available);
    }

    [Fact]
    public void Create_fails_closed_on_missing_duplicate_or_malformed_row_ids_and_missing_table()
    {
        Assert.Equal("free-water-config-meta-missing", FreeWaterConfigReader.Create([Row("""{"id":2}""")]).Error);
        Assert.Equal("free-water-config-meta-duplicate", FreeWaterConfigReader.Create([Row(ValidMeta), Row(ValidMeta)]).Error);
        Assert.Equal("free-water-config-row-id-invalid", FreeWaterConfigReader.Create([Row("""{"id":"-1"}""")]).Error);
        Assert.Equal("free-water-config-row-id-invalid", FreeWaterConfigReader.Create([Row("""{"$freeWaterNum":[7,30]}""")]).Error);
        var missing = FreeWaterConfigReader.Load(null);
        Assert.False(missing.Available); Assert.Equal("free-water-config-table-missing", missing.Error); Assert.Empty(missing.Windows);
    }

    [Theory]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[11,14,18]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[14,11]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[-1,11]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[0,25]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[11.5,14]]}""")]
    public void Create_rejects_missing_invalid_fractional_or_overlapping_windows(string meta)
    {
        var config = FreeWaterConfigReader.Create([Row(meta)]);
        Assert.False(config.Available); Assert.Equal("free-water-config-windows-invalid", config.Error); Assert.Empty(config.Windows);
    }

    [Theory]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[11,14],[13,17]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[11,14],[11,14]]}""")]
    public void Create_rejects_overlapping_windows_instead_of_picking_a_first_slot(string meta)
    {
        var config = FreeWaterConfigReader.Create([Row(meta)]);
        Assert.False(config.Available); Assert.Equal("free-water-config-windows-overlap", config.Error); Assert.Empty(config.Windows);
    }

    [Theory]
    [InlineData("""{"id":-1,"$freeWaterTime":[[11,14]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[8,30],"$freeWaterTime":[[11,14]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,0],"$freeWaterTime":[[11,14]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,-1],"$freeWaterTime":[[11,14]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,1.5],"$freeWaterTime":[[11,14]]}""")]
    [InlineData("""{"id":-1,"$freeWaterNum":[7,30,1],"$freeWaterTime":[[11,14]]}""")]
    public void Create_rejects_missing_wrong_item_nonpositive_or_nonintegral_reward(string meta)
    {
        var config = FreeWaterConfigReader.Create([Row(meta)]);
        Assert.False(config.Available); Assert.Equal("free-water-config-reward-invalid", config.Error);
        Assert.Equal(0, config.RewardItemId); Assert.Equal(0, config.RewardCount);
    }
}
