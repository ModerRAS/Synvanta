using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeAffordabilityTests
{
    private static readonly string[] CostRows =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""",
        """{"id":2300201,"fLvl":1,"gldCost":100,"lvlUpCost":[22002,5]}""",
        """{"id":2300301,"fLvl":1,"gldCost":50,"lvlUpCost":[22003,2]}""",
        """{"id":2300401,"fLvl":1,"gldCost":700,"lvlUpCost":[22004,1]}""",
    ];
    private static FlowerUpgradeCostProjectionReport Costs()
    {
        var config = FlowerUpgradeCostConfigReader.Create(CostRows.Select(static s => JsonNode.Parse(s)!.AsObject()).ToArray());
        var levels = FlowerCultivateLevelReader.Read(JsonNode.Parse("""
            {"cultivateTot":{"cultivateMap":{
              "23001":{"lvl":1},"23002":{"lvl":1},"23003":{"lvl":1},"23004":{"lvl":1},
              "23005":{"lvl":2},"23006":{"lvl":3},"bad":{"lvl":1}
            }}}
            """));
        return FlowerUpgradeCostProjector.Project(levels, config);
    }

    [Fact]
    public void Nominal_affordability_distinguishes_gold_only_both_essence_only_affordable_and_not_priced()
    {
        var costs = Costs();
        var report = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"gld":75,"bag":{"22001":1,"22002":4,"22003":2,"22004":10}}}}
            """), costs);
        Assert.True(report.Evaluated); Assert.Null(report.Error);
        Assert.Contains("flower-upgrade-cultivate-key-invalid", report.MapIssues);
        Assert.Equal([23001L, 23002L, 23003L, 23004L, 23005L, 23006L], report.Candidates.Select(static c => c.FlowerId));
        Assert.Equal(FlowerUpgradeAffordabilityStatus.InsufficientGold, report.Candidates[0].Status);
        Assert.Equal("flower-upgrade-nominal-gold-insufficient", report.Candidates[0].Reason); Assert.Equal(75, report.Candidates[0].GoldBalance); Assert.Equal(1, report.Candidates[0].EliteBalance);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.InsufficientGoldAndElite, report.Candidates[1].Status);
        Assert.Equal("flower-upgrade-nominal-gold-and-elite-insufficient", report.Candidates[1].Reason); Assert.Equal(4, report.Candidates[1].EliteBalance);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.AffordableOnly, report.Candidates[2].Status); Assert.Null(report.Candidates[2].Reason); Assert.Equal(2, report.Candidates[2].EliteBalance);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.InsufficientGold, report.Candidates[3].Status);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.NotPriced, report.Candidates[4].Status); Assert.Equal("flower-upgrade-cost-missing-for-level", report.Candidates[4].Reason); Assert.Null(report.Candidates[4].EliteBalance); Assert.False(report.Candidates[4].EliteKnown); Assert.True(report.Candidates[4].GoldKnown);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.NotPriced, report.Candidates[5].Status); Assert.Equal("flower-upgrade-max-level-reached", report.Candidates[5].Reason);
        Assert.Single(report.Candidates, static c => c.Status == FlowerUpgradeAffordabilityStatus.AffordableOnly);
    }

    [Fact]
    public void Insufficient_essence_alone_and_exact_cost_boundary_are_nominal_only_not_reserve_guard_permission()
    {
        var costs = Costs();
        var essenceShort = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"gld":1000,"bag":{"22001":0,"22002":5,"22003":2,"22004":1}}}}
            """), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.InsufficientElite, essenceShort.Candidates[0].Status); Assert.Equal("flower-upgrade-nominal-elite-insufficient", essenceShort.Candidates[0].Reason);
        Assert.Equal(0, essenceShort.Candidates[0].EliteBalance);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.AffordableOnly, essenceShort.Candidates[1].Status);
        var exact = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"gld":80,"bag":{"22001":1,"22002":5,"22003":2,"22004":1}}}}
            """), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.AffordableOnly, exact.Candidates[0].Status); Assert.Equal(80, exact.Candidates[0].GoldBalance); Assert.Equal(1, exact.Candidates[0].EliteBalance);
    }

    [Fact]
    public void Missing_or_invalid_inventory_components_yield_unknown_for_each_priced_candidate_without_zero_or_cross_source_guess()
    {
        var costs = Costs();
        var noGold = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"bag":{"22001":1,"22002":4,"22003":2,"22004":10}}}}
            """), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.BalanceUnknown, noGold.Candidates[0].Status); Assert.Equal("flower-upgrade-gold-balance-unknown", noGold.Candidates[0].Reason);
        Assert.False(noGold.Candidates[0].GoldKnown); Assert.True(noGold.Candidates[0].EliteKnown); Assert.Null(noGold.Candidates[0].GoldBalance); Assert.Equal(1, noGold.Candidates[0].EliteBalance);
        var invalidGold = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"gld":-1,"bag":{"11":999,"22001":1,"22002":4,"22003":2,"22004":10}}}}
            """), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.BalanceUnknown, invalidGold.Candidates[0].Status); Assert.False(invalidGold.Candidates[0].GoldKnown);
        var noBag = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""{"$usrTot":{"data":{"gld":1000}}}"""), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.BalanceUnknown, noBag.Candidates[0].Status); Assert.Equal("flower-upgrade-elite-balance-unknown", noBag.Candidates[0].Reason); Assert.True(noBag.Candidates[0].GoldKnown); Assert.False(noBag.Candidates[0].EliteKnown);
        var absentElite = FlowerUpgradeAffordabilityProjector.Project(JsonNode.Parse("""
            {"$usrTot":{"data":{"gld":1000,"bag":{"22001":1,"22002":4,"22004":10}}}}
            """), costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.AffordableOnly, absentElite.Candidates[0].Status); Assert.True(absentElite.Candidates[0].EliteKnown); Assert.Equal(1, absentElite.Candidates[0].EliteBalance);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.BalanceUnknown, absentElite.Candidates[2].Status); Assert.Equal("flower-upgrade-elite-balance-unknown", absentElite.Candidates[2].Reason); Assert.Null(absentElite.Candidates[2].EliteBalance); Assert.False(absentElite.Candidates[2].EliteKnown);
        var allUnknown = FlowerUpgradeAffordabilityProjector.Project(null, costs);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.BalanceUnknown, allUnknown.Candidates[0].Status); Assert.Equal("flower-upgrade-gold-and-elite-balance-unknown", allUnknown.Candidates[0].Reason);
        Assert.Equal(FlowerUpgradeAffordabilityStatus.NotPriced, allUnknown.Candidates[4].Status); Assert.Equal("flower-upgrade-cost-missing-for-level", allUnknown.Candidates[4].Reason);
    }

    [Fact]
    public void Unavailable_cost_projection_null_inventory_or_invalid_inventory_request_yields_no_results()
    {
        var costs = Costs();
        var badCosts = FlowerUpgradeCostProjector.Project(null, null);
        var a = FlowerUpgradeAffordabilityProjector.Project(badCosts, (FlowerUpgradeInventoryReport?)null);
        Assert.False(a.Evaluated); Assert.Equal("flower-upgrade-cultivate-map-unavailable", a.Error); Assert.Empty(a.Candidates);
        var b = FlowerUpgradeAffordabilityProjector.Project(costs, null);
        Assert.False(b.Evaluated); Assert.Equal("flower-upgrade-inventory-unavailable", b.Error); Assert.Empty(b.Candidates);
        var badRequest = new FlowerUpgradeInventoryReport(false, null, null, "e", false, null, "e", new Dictionary<long, long>(), [], "flower-upgrade-item-id-invalid");
        var c = FlowerUpgradeAffordabilityProjector.Project(costs, badRequest);
        Assert.False(c.Evaluated); Assert.Equal("flower-upgrade-item-id-invalid", c.Error); Assert.Empty(c.Candidates);
        Assert.False(FlowerUpgradeAffordabilityProjector.Project(costs, (FlowerUpgradeInventoryReport?)null).Evaluated);
    }
}
