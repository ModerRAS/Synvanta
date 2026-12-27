using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeCostProjectionTests
{
    private static FlowerUpgradeCostConfig CostConfig() => FlowerUpgradeCostConfigReader.Create([
        JsonNode.Parse("""{"id":-1,"$lvlMax":3}""")!.AsObject(),
        JsonNode.Parse("""{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""")!.AsObject(),
    ]);
    private static FlowerCultivateMapReport LevelMap() => FlowerCultivateLevelReader.Read(JsonNode.Parse("""
        {"cultivateTot":{"cultivateMap":{
          "23001":{"lvl":1},
          "23002":{"level":3},
          "23003":{"lv":2},
          "23004":{"lvl":4},
          "23006":{"lvl":1,"level":2},
          "23007":[],
          "bad":{"lvl":1}
        }}}
        """));

    [Fact]
    public void Joins_healthy_levels_in_order_to_exact_costs_cap_missing_and_out_of_range()
    {
        var levels = LevelMap();
        Assert.True(levels.MapKnown); Assert.Equal(4, levels.Flowers.Count); Assert.Equal(3, levels.Issues.Count);
        var report = FlowerUpgradeCostProjector.Project(levels, CostConfig());
        Assert.True(report.CostsProjectable); Assert.Null(report.Error);
        Assert.Equal(3, report.MapIssues.Count);
        Assert.Contains("flower-upgrade-cultivate-key-invalid", report.MapIssues); Assert.Contains("flower-upgrade-cultivate-level-invalid:23006", report.MapIssues); Assert.Contains("flower-upgrade-cultivate-row-invalid:23007", report.MapIssues);
        Assert.Equal([23001L, 23002L, 23003L, 23004L], report.Candidates.Select(static c => c.FlowerId));
        var priced = report.Candidates[0];
        Assert.Equal(FlowerUpgradeCostStatus.UpgradableCostResolved, priced.Status); Assert.Null(priced.Reason); Assert.Equal(1, priced.CurrentLevel);
        Assert.Equal(new FlowerUpgradeCostRow(23001, 1, 80, 22001, 1), priced.Cost);
        Assert.Equal(FlowerUpgradeCostStatus.MaxLevelReached, report.Candidates[1].Status); Assert.Null(report.Candidates[1].Cost); Assert.Equal("flower-upgrade-max-level-reached", report.Candidates[1].Reason);
        Assert.Equal(FlowerUpgradeCostStatus.CostMissing, report.Candidates[2].Status); Assert.Null(report.Candidates[2].Cost); Assert.Equal("flower-upgrade-cost-missing-for-level", report.Candidates[2].Reason);
        Assert.Equal(FlowerUpgradeCostStatus.LevelOutsideConfiguredMaximum, report.Candidates[3].Status); Assert.Null(report.Candidates[3].Cost); Assert.Equal("flower-upgrade-level-outside-configured-maximum", report.Candidates[3].Reason);
        Assert.Single(report.Candidates, static c => c.Status == FlowerUpgradeCostStatus.UpgradableCostResolved);
    }

    [Fact]
    public void Missing_unknown_or_invalid_inputs_never_produce_candidates()
    {
        var levels = LevelMap();
        var missingMap = FlowerCultivateLevelReader.Read(new JsonObject());
        var a = FlowerUpgradeCostProjector.Project(missingMap, CostConfig());
        Assert.False(a.CostsProjectable); Assert.Equal("flower-upgrade-cultivate-map-unavailable", a.Error); Assert.Empty(a.Candidates); Assert.Empty(a.MapIssues);
        var b = FlowerUpgradeCostProjector.Project(levels, FlowerUpgradeCostConfig.Invalid("flower-cost-config-cost-invalid"));
        Assert.False(b.CostsProjectable); Assert.Equal("flower-cost-config-cost-invalid", b.Error); Assert.Empty(b.Candidates);
        Assert.False(FlowerUpgradeCostProjector.Project(null, CostConfig()).CostsProjectable);
        var noCost = FlowerUpgradeCostProjector.Project(levels, null);
        Assert.False(noCost.CostsProjectable); Assert.Equal("flower-cost-config-unavailable", noCost.Error); Assert.Empty(noCost.Candidates);
    }

    [Fact]
    public void Known_empty_or_all_bad_map_is_not_an_error_but_yields_no_cost_candidates_or_keeps_issues_only()
    {
        var empty = FlowerUpgradeCostProjector.Project(FlowerCultivateLevelReader.Read(JsonNode.Parse("""{"cultivateTot":{"cultivateMap":{}}}""")), CostConfig());
        Assert.True(empty.CostsProjectable); Assert.Empty(empty.Candidates); Assert.Empty(empty.MapIssues);
        var bad = FlowerUpgradeCostProjector.Project(FlowerCultivateLevelReader.Read(JsonNode.Parse("""{"cultivateTot":{"cultivateMap":{"23001":{"lvl":0}}}}""")), CostConfig());
        Assert.True(bad.CostsProjectable); Assert.Empty(bad.Candidates); Assert.Equal(["flower-upgrade-cultivate-level-invalid:23001"], bad.MapIssues);
    }
}
