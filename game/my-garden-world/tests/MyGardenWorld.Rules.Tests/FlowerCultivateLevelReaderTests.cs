using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerCultivateLevelReaderTests
{
    private static JsonObject Sync(string mapJson) => new()
    {
        ["cultivateTot"] = new JsonObject { ["cultivateMap"] = JsonNode.Parse(mapJson) },
    };

    [Fact]
    public void Reads_positive_ids_and_consistent_level_synonyms_in_sorted_order()
    {
        var map = """{"20001":{"lvl":3},"20002":{"level":2.0},"20003":{"lv":"bad"}}""";
        // Invalid string level must reject its row; numeric double-backed integral levels remain valid.
        var report = FlowerCultivateLevelReader.Read(Sync(map));
        Assert.True(report.MapKnown);
        Assert.Null(report.Error);
        Assert.Equal([(20001L, 3L), (20002L, 2L)], report.Flowers.Select(static row => (row.FlowerId, row.Level)));
        Assert.Equal("flower-upgrade-cultivate-level-invalid:20003", Assert.Single(report.Issues));

        var synonyms = FlowerCultivateLevelReader.Read(Sync("""{"2":{"flowerId":2,"lvl":3,"level":3,"lv":3}}"""));
        Assert.Equal(3, Assert.Single(synonyms.Flowers).Level);
        Assert.Empty(synonyms.Issues);
    }

    [Fact]
    public void Contradictory_levels_bad_flower_id_and_invalid_rows_are_isolated_without_fallback()
    {
        var map = """{"1":{"flowerId":2,"lvl":1},"2":{"lvl":2,"lv":3},"3":{"lvl":0},"4":{"lvl":1.5},"5":{"lvl":"2"},"6":[],"7":{},"01":{"lvl":4},"x":{"lvl":1}}""";
        var report = FlowerCultivateLevelReader.Read(Sync(map));
        Assert.True(report.MapKnown);
        Assert.Empty(report.Flowers);
        Assert.Contains("flower-upgrade-cultivate-flower-id-invalid:1", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-level-invalid:2", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-level-invalid:3", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-level-invalid:4", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-level-invalid:5", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-row-invalid:6", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-level-invalid:7", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-key-duplicate:1", report.Issues);
        Assert.Contains("flower-upgrade-cultivate-key-invalid", report.Issues);
    }

    [Fact]
    public void Missing_or_noncanonical_maps_are_unknown_while_empty_canonical_map_is_known_empty()
    {
        JsonNode?[] bad = [null, new JsonArray(), new JsonObject(), new JsonObject { ["cultivateTot"] = new JsonObject() },
            new JsonObject { ["cultivate"] = new JsonObject { ["cultivateMap"] = new JsonObject { ["1"] = new JsonObject { ["lvl"] = 1 } } } },
            new JsonObject { ["cultivateMap"] = new JsonObject { ["1"] = new JsonObject { ["lvl"] = 1 } } },
            new JsonObject { ["cultivateTot"] = new JsonObject { ["cultivateMap"] = new JsonArray() } }];
        foreach (var sync in bad)
        {
            var unknown = FlowerCultivateLevelReader.Read(sync);
            Assert.False(unknown.MapKnown);
            Assert.Equal("flower-upgrade-cultivate-map-unavailable", unknown.Error);
            Assert.Empty(unknown.Flowers);
        }
        var empty = FlowerCultivateLevelReader.Read(Sync("{}"));
        Assert.True(empty.MapKnown);
        Assert.Empty(empty.Flowers);
        Assert.Empty(empty.Issues);
    }
}
