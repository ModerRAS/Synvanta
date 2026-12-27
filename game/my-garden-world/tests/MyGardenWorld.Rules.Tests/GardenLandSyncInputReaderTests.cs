using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandSyncInputReaderTests
{
    private static readonly long Now = DateTimeOffset.Parse("2026-12-27T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    [Fact]
    public void Canonical_land_map_decodes_numeric_states_times_and_missing_fields_then_summarize_classifies_strictly()
    {
        var sync = JsonNode.Parse("""
        {"$usrLandTot":{"usrLand":{"landMap":{
          "1003":{"state":2,"nextTime":"2026-12-27T11:30:00+08:00"},
          "1001":{"state":3,"nextTime":"bad"},
          "1002":{"state":2,"nextTime":"not-a-time"},
          "1005":{"state":2,"nextTime":"bad"},
          "1004":{"state":0},
          "1006":{},
          "1007":{"state":1},
          "1008":{"state":2,"nextTime":"2026-12-27T03:30:00.001Z"},
          "1009":{"state":2,"nextTime":12345}
        }}}}
        """);
        var input = GardenLandSyncInputReader.Read(sync);
        Assert.True(input.Known); Assert.Null(input.Error); Assert.Equal(9, input.Rows.Count);
        var report = GardenLandStateRules.Summarize(input.Rows, Now);
        Assert.True(report.Evaluated); Assert.Equal([1001L, 1003], report.MatureLandIds);
        Assert.Equal([1004L, 1006], report.EmptyLandIds);
        Assert.Equal([1002L, 1005, 1007, 1008, 1009], report.GrowingLandIds);
        Assert.Equal(new long[] { 1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009 }, report.Rows.Select(static row => row.LandId));
        Assert.Null(input.Rows.Single(static row => row.LandId == 1009).NextTimeUnixMs);
    }

    [Fact]
    public void Missing_aliases_bad_keys_and_malformed_states_fail_closed_without_partial_rows()
    {
        foreach (var json in new[] { "{}", "{\"$usrLandTot\":{}}", "{\"usrLandTot\":{\"usrLand\":{\"landMap\":{}}}}", "{\"$usrLandTot\":{\"usrLand\":{\"landMap\":null}}}", "{\"$usrLandTot\":{\"usrLand\":{\"landMap\":[]}}}" })
        {
            var read = GardenLandSyncInputReader.Read(JsonNode.Parse(json)); Assert.False(read.Known); Assert.Equal("garden-land-map-unavailable", read.Error); Assert.Empty(read.Rows);
        }
        foreach (var json in new[] { "{\"0\":{}}", "{\"01\":{}}", "{\"-1\":{}}", "{\"abc\":{}}", "{\"1\":null}", "{\"1\":3}", "{\"1\":[]}", "{\"1\":{\"state\":-1}}", "{\"1\":{\"state\":1.5}}", "{\"1\":{\"state\":\"1\"}}", "{\"1\":{\"state\":true}}", "{\"1\":{\"state\":[]}}" })
        {
            var root = JsonNode.Parse("{\"$usrLandTot\":{\"usrLand\":{\"landMap\":" + json + "}}}");
            var read = GardenLandSyncInputReader.Read(root); Assert.False(read.Known); Assert.Equal("garden-land-row-invalid", read.Error); Assert.Empty(read.Rows);
        }
        Assert.False(GardenLandSyncInputReader.Read(null).Known);
        Assert.False(GardenLandSyncInputReader.Read(JsonNode.Parse("[]")).Known);
    }

    [Fact]
    public void Empty_map_is_known_empty_and_exact_due_millisecond_boundary_matches()
    {
        var empty = GardenLandSyncInputReader.Read(JsonNode.Parse("{\"$usrLandTot\":{\"usrLand\":{\"landMap\":{}}}}")); Assert.True(empty.Known); Assert.Empty(empty.Rows); Assert.True(GardenLandStateRules.Summarize(empty.Rows, Now).Evaluated);
        var exact = DateTimeOffset.FromUnixTimeMilliseconds(Now).UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        var read = GardenLandSyncInputReader.Read(JsonNode.Parse("{\"$usrLandTot\":{\"usrLand\":{\"landMap\":{\"9\":{\"state\":2,\"nextTime\":\"" + exact + "\"}}}}}")); Assert.True(read.Known); Assert.Equal(Now, read.Rows[0].NextTimeUnixMs);
        Assert.Equal([9L], GardenLandStateRules.Summarize(read.Rows, Now).MatureLandIds);
        Assert.Empty(GardenLandStateRules.Summarize(read.Rows, Now - 1).MatureLandIds);
    }
}
