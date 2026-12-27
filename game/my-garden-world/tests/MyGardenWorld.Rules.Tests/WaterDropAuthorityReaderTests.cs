using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterDropAuthorityReaderTests
{
    private static JsonNode Json(string text) => JsonNode.Parse(text)!;

    [Fact]
    public void First_explicit_own_key_in_documented_chain_wins()
    {
        var report = WaterDropAuthorityReader.Read(Json("""
            {"$usrTot":{"data":{"bag":{"7":15},"itemMap":{"7":99}},"usr":{"bag":{"7":77}}}}
            """));
        Assert.True(report.Known);
        Assert.Equal(15, report.Count);
        Assert.Equal("$usrTot.data.bag[7]", report.SourcePath);
        Assert.Null(report.Issue);
    }

    [Fact]
    public void All_documented_locations_are_supported_in_order_and_numeric_string_nonnegative_integer_is_strict()
    {
        (string Json, string Path, long Value)[] cases =
        [
            ("""{"$usrTot":{"data":{"itemMap":{"7":21}}}}""", "$usrTot.data.itemMap[7]", 21),
            ("""{"$usrTot":{"usr":{"bag":{"7":"22"}}}}""", "$usrTot.usr.bag[7]", 22),
            ("""{"$usrTot":{"usr":{"itemMap":{"7":23}}}}""", "$usrTot.usr.itemMap[7]", 23),
            ("""{"$usrTot":{"bag":{"7":24}}}""", "$usrTot.bag[7]", 24),
            ("""{"$usrTot":{"itemMap":{"7":25}}}""", "$usrTot.itemMap[7]", 25),
            ("""{"$usrTot":{"oi":{"bd":{"7":26}}}}""", "$usrTot.oi.bd[7]", 26),
            ("""{"oi":{"bd":{"7":27}}}""", "oi.bd[7]", 27),
            ("""{"$usrTot":{"data":{"bag":{"7":0}}}}""", "$usrTot.data.bag[7]", 0),
        ];
        foreach (var (json, path, value) in cases)
        {
            var report = WaterDropAuthorityReader.Read(Json(json));
            Assert.True(report.Known);
            Assert.Equal(value, report.Count);
            Assert.Equal(path, report.SourcePath);
        }
    }

    [Fact]
    public void Invalid_or_null_own_value_blocks_without_falling_through_and_missing_chain_is_unknown()
    {
        foreach (var bad in new[] { "\"-1\"", "-1", "1.5", "\"1.5\"", "\" 25\"", "null", "true" })
        {
            var report = WaterDropAuthorityReader.Read(Json("""{"$usrTot":{"data":{"bag":{"7":""" + bad + """},"itemMap":{"7":99}}}}"""));
            Assert.False(report.Known);
            Assert.Null(report.Count);
            Assert.Null(report.SourcePath);
            Assert.StartsWith("water-drop-balance-invalid:$usrTot.data.bag[7]", report.Issue);
        }
        Assert.Equal("water-drop-authority-unavailable", WaterDropAuthorityReader.Read(Json("{}")).Issue);
        Assert.Equal("water-drop-authority-unavailable", WaterDropAuthorityReader.Read(null).Issue);
        var badShape = WaterDropAuthorityReader.Read(Json("""{"$usrTot":[]}"""));
        Assert.False(badShape.Known);
        Assert.StartsWith("water-drop-map-shape-invalid:", badShape.Issue);
        // An unrelated key does not count as owning item 7.
        Assert.Equal("water-drop-authority-unavailable", WaterDropAuthorityReader.Read(Json("""{"$usrTot":{"data":{"bag":{"70":5}}}}""")).Issue);
    }
}
