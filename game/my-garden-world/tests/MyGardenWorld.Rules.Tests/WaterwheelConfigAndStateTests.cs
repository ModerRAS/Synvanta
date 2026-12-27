using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelConfigAndStateTests
{
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private const string Limits = "\"$bucketCreateCd\":30,\"$bucketExistMax\":8,\"$bucketGetMax\":60";
    private const string Rewards = "\"$bucketWaterNum\":[[7,3,2000],[7,4,2000],[7,5,2000],[7,6,2000],[7,7,2000]]";
    private static WaterwheelStaticConfig ValidConfig() => WaterwheelConfigReader.Create([Row("{\"id\":-1," + Limits + "," + Rewards + "}")]);

    [Fact]
    public void Config_reads_positive_limits_and_water7_reward_bands_without_selecting_probabilities()
    {
        var config = WaterwheelConfigReader.Create([Row("{\"id\":-1," + Limits + "," + Rewards + ",\"$bucketAdvRate\":1000}")]);
        Assert.True(config.Available); Assert.Null(config.Error);
        Assert.Equal(30, config.BucketCreateSeconds); Assert.Equal(30000, config.BucketCreateMilliseconds);
        Assert.Equal(8, config.BucketExistMax); Assert.Equal(60, config.BucketGetMax);
        Assert.Equal([3, 4, 5, 6, 7], config.WaterRewards.Select(static b => b.Amount));
        Assert.Equal(10000, config.TotalRewardWeight); Assert.Equal(3, config.MinimumWaterReward); Assert.Equal(7, config.MaximumWaterReward);
        var doubleBacked = Row("""{"id":-1,"$bucketCreateCd":30.0,"$bucketExistMax":8.0,"$bucketGetMax":60.0,"$bucketWaterNum":[[7.0,3.0,1.0],[7,7,1]]}""");
        var decimalConfig = WaterwheelConfigReader.Create([doubleBacked]);
        Assert.True(decimalConfig.Available); Assert.Equal([3, 7], decimalConfig.WaterRewards.Select(static b => b.Amount));
    }

    [Theory]
    [InlineData("""{"id":-1,"$bucketCreateCd":0,"$bucketExistMax":8,"$bucketGetMax":60,"$bucketWaterNum":[[7,3,1]]}""")]
    [InlineData("""{"id":-1,"$bucketCreateCd":30,"$bucketExistMax":1.5,"$bucketGetMax":60,"$bucketWaterNum":[[7,3,1]]}""")]
    [InlineData("""{"id":-1,"$bucketCreateCd":30,"$bucketExistMax":8,"$bucketGetMax":-1,"$bucketWaterNum":[[7,3,1]]}""")]
    public void Config_rejects_missing_nonpositive_or_nonintegral_limits(string row)
    {
        var config = WaterwheelConfigReader.Create([Row(row)]);
        Assert.False(config.Available); Assert.Equal("waterwheel-config-limits-invalid", config.Error);
        Assert.Equal(0, config.BucketGetMax); Assert.Empty(config.WaterRewards);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""[]""")]
    [InlineData("""[[8,3,2000]]""")]
    [InlineData("""[[7,0,2000]]""")]
    [InlineData("""[[7,3,0]]""")]
    [InlineData("""[[7,3,1.5]]""")]
    [InlineData("""[[7,3,2000],[7,3,1000]]""")]
    [InlineData("""[[7,3,2000,1]]""")]
    [InlineData("""[[7,3,9223372036854775807],[7,4,1]]""")]
    public void Config_rejects_wrong_item_bad_or_duplicate_bands_and_weight_overflow(string rewards)
    {
        var config = WaterwheelConfigReader.Create([Row("{\"id\":-1," + Limits + ",\"$bucketWaterNum\":" + rewards + "}")]);
        Assert.False(config.Available); Assert.Equal("waterwheel-config-rewards-invalid", config.Error);
        Assert.Equal(0, config.TotalRewardWeight);
    }

    [Fact]
    public void Config_rejects_missing_malformed_or_duplicate_meta_and_missing_table_without_defaults()
    {
        Assert.Equal("waterwheel-config-meta-missing", WaterwheelConfigReader.Create([Row("""{"id":1}""")]).Error);
        var valid = "{\"id\":-1," + Limits + "," + Rewards + "}";
        Assert.Equal("waterwheel-config-meta-duplicate", WaterwheelConfigReader.Create([Row(valid), Row(valid)]).Error);
        Assert.Equal("waterwheel-config-row-id-invalid", WaterwheelConfigReader.Create([Row("""{"id":null}""")]).Error);
        var missing = WaterwheelConfigReader.Load(null);
        Assert.False(missing.Available); Assert.Equal("waterwheel-config-table-missing", missing.Error); Assert.Equal(0, missing.BucketExistMax);
    }

    [Fact]
    public void Server_state_reader_requires_complete_nonnegative_count_and_positive_video_ordinals_or_fails_closed()
    {
        var direct = WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":2,"advList":[7,3,3]}}"""));
        Assert.True(direct.Known); Assert.Null(direct.Error); Assert.Equal(2, direct.Snapshot!.ClaimedCount);
        Assert.Equal([3, 7], direct.Snapshot.VideoBucketNumbers);
        var both = WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":2,"advList":[3,7]},"waterwheelTot":{"waterwheel":{"count":2,"advList":[3,7]}}}"""));
        Assert.True(both.Known); Assert.Equal(2, both.Snapshot!.ClaimedCount);
        JsonNode?[] bad =
        [
            null, new JsonObject(), new JsonObject { ["waterwheel"] = 1 }, new JsonObject { ["waterwheelTot"] = new JsonArray() },
            new JsonObject { ["waterwheelTot"] = new JsonObject { ["waterwheel"] = 1 } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["advList"] = new JsonArray() } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = -1, ["advList"] = new JsonArray() } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = 1.5, ["advList"] = new JsonArray() } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = 1 } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = 1, ["advList"] = 3 } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = 1, ["advList"] = new JsonArray(0) } },
            new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = 1, ["advList"] = new JsonArray(2.5) } },
        ];
        foreach (var json in bad)
        {
            var read = WaterwheelServerStateReader.Read(json);
            Assert.False(read.Known); Assert.Null(read.Snapshot); Assert.NotNull(read.Error);
        }
        Assert.Equal("waterwheel-state-conflict", WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":1,"advList":[]},"waterwheelTot":{"waterwheel":{"count":2,"advList":[]}}}""")).Error);
        Assert.Equal("waterwheel-state-missing", WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":null,"waterwheelTot":{}}""")).Error);
        Assert.Equal("waterwheel-state-shape-invalid", WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":null,"waterwheelTot":{"waterwheel":[]}}""")).Error);
    }

    [Fact]
    public void Quota_projection_is_server_count_only_and_never_claims_a_locally_stored_bucket_exists()
    {
        var config = ValidConfig();
        var server = WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":2,"advList":[3,7]}}"""));
        var projection = WaterwheelQuotaPlanner.Evaluate(server, config);
        Assert.True(projection.Known); Assert.Null(projection.Reason); Assert.True(projection.PreflightOnly); Assert.False(projection.WritesSupported);
        Assert.Equal(2, projection.ClaimedBucketCount); Assert.Equal(60, projection.DailyLimit); Assert.Equal(58, projection.RemainingClaimCount);
        Assert.Equal(3, projection.NextClaimOrdinalCandidate); Assert.True(projection.NextCandidateMarkedVideo); Assert.False(projection.LocalStoredBucketKnown);
        var exhausted = WaterwheelQuotaPlanner.Evaluate(WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":60,"advList":[3]}}""")), config);
        Assert.True(exhausted.Known); Assert.Equal(0, exhausted.RemainingClaimCount); Assert.Null(exhausted.NextClaimOrdinalCandidate); Assert.False(exhausted.NextCandidateMarkedVideo);
        var over = WaterwheelQuotaPlanner.Evaluate(WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":65,"advList":[]}}""")), config);
        Assert.Equal(0, over.RemainingClaimCount); Assert.Null(over.NextClaimOrdinalCandidate);
        var last = WaterwheelQuotaPlanner.Evaluate(WaterwheelServerStateReader.Read(JsonNode.Parse("""{"waterwheel":{"count":59,"advList":[60,999]}}""")), config);
        Assert.Equal(60, last.NextClaimOrdinalCandidate); Assert.True(last.NextCandidateMarkedVideo);
        var unknown = WaterwheelQuotaPlanner.Evaluate(WaterwheelServerStateRead.Unknown("waterwheel-state-missing"), config);
        Assert.False(unknown.Known); Assert.Equal("waterwheel-server-state-unknown", unknown.Reason); Assert.Null(unknown.NextClaimOrdinalCandidate);
        var badConfig = WaterwheelQuotaPlanner.Evaluate(server, WaterwheelStaticConfig.Invalid("x"));
        Assert.False(badConfig.Known); Assert.Equal("waterwheel-config-unavailable", badConfig.Reason); Assert.False(badConfig.WritesSupported);
    }
}
