using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradePaybackGuardTests
{
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private static readonly string[] StandardLevels =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":2,"frequencys":2,"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cropGets":5,"frequencys":5,"cd":50}""",
    ];
    private static readonly string[] StandardFlowers = ["""{"id":-1}""", """{"id":23001,"gld":18}"""];
    private static readonly string[] BoundaryBaseRows =
    [
        """{"id":-1,"$lvlMax":2}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":1,"frequencys":1,"cd":1}""",
        """{"id":2300102,"fLvl":2,"gldCost":0,"cropGets":2,"frequencys":1,"cd":1}""",
    ];
    private static readonly string[] NoGainProductionRows =
    [
        """{"id":-1,"$lvlMax":2}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":0,"cropGets":1,"frequencys":1,"cd":55}""",
    ];
    private static readonly string[] SlowProductionRows =
    [
        """{"id":-1,"$lvlMax":2}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":100}""",
        """{"id":2300102,"fLvl":2,"gldCost":0,"cropGets":2,"frequencys":2,"cd":1000}""",
    ];
    private static readonly string[] NoGainCostRows =
    [
        """{"id":-1,"$lvlMax":2}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""",
        """{"id":2300102,"fLvl":2,"gldCost":0}""",
    ];

    [Fact]
    public void Standard_flower_metric_uses_per_drop_gain_and_both_paybacks_are_within_three_days()
    {
        var levels = StandardLevels.Select(Row).ToArray(); var flowers = StandardFlowers.Select(Row).ToArray();
        var production = FlowerUpgradeProductionConfigReader.Create(levels, flowers);
        var costs = FlowerUpgradeCostConfigReader.Create(levels);
        var report = FlowerUpgradePaybackGuard.Evaluate(production, costs, 23001, 1, null);
        Assert.True(report.Passed); Assert.Equal("flower-upgrade-payback-preconditions-pass", report.Reason);
        Assert.Equal(9, report.SellPrice); Assert.Equal(1, report.CurrentPerDropNet); Assert.Equal(3, report.NextPerDropNet);
        Assert.Equal(1440, report.WaterNetFlowerDeltaPerDay);
        Assert.InRange(report.SinglePlotNetFlowerDeltaPerDay!.Value, 785.44m, 785.47m);
        Assert.InRange(report.SinglePlotPaybackDays!.Value, 0.0112m, 0.0114m); Assert.InRange(report.WaterPaybackDays!.Value, 0.00616m, 0.00618m);
    }

    private static (FlowerUpgradeProductionConfig Production, FlowerUpgradeCostConfig Costs) Boundary(long goldCost, string nextMetrics = """ "cropGets":2,"frequencys":1,"cd":1""")
    {
        var levels = BoundaryBaseRows.Select(Row).ToArray();
        // Use an explicit cost row for the boundary amount instead of the production table's default gldCost.
        levels[1] = Row("{\"id\":2300101,\"fLvl\":1,\"gldCost\":" + goldCost + ",\"lvlUpCost\":[22001,1],\"cropGets\":1,\"frequencys\":1,\"cd\":1}");
        levels[2] = Row("{\"id\":2300102,\"fLvl\":2,\"gldCost\":0," + nextMetrics + "}");
        var production = FlowerUpgradeProductionConfigReader.Create(levels, [Row("""{"id":23001,"gld":100}""")]);
        var costs = FlowerUpgradeCostConfigReader.Create(levels);
        Assert.True(production.Available, production.Error); Assert.True(costs.Available, costs.Error);
        return (production, costs);
    }

    [Fact]
    public void Exact_water_basis_boundary_passes_and_one_more_gold_is_too_slow_without_rounding_up_allowance()
    {
        var settings = new FlowerUpgradeGuardSettings(SellPriceRate: 0.5m);
        var pass = Boundary(108_000); var accepted = FlowerUpgradePaybackGuard.Evaluate(pass.Production, pass.Costs, 23001, 1, settings);
        Assert.True(accepted.Passed); Assert.Equal(50, accepted.SellPrice); Assert.Equal(0, accepted.CurrentPerDropNet); Assert.Equal(1, accepted.NextPerDropNet);
        Assert.Equal(86400, accepted.SinglePlotNetFlowerDeltaPerDay); Assert.Equal(720, accepted.WaterNetFlowerDeltaPerDay); Assert.Equal(3m, accepted.WaterPaybackDays);
        var slow = Boundary(108_001); var rejected = FlowerUpgradePaybackGuard.Evaluate(slow.Production, slow.Costs, 23001, 1, settings);
        Assert.False(rejected.Passed); Assert.Equal("flower-upgrade-payback-too-slow", rejected.Reason); Assert.True(rejected.WaterPaybackDays > 3m); Assert.True(rejected.SinglePlotPaybackDays < 3m);
    }

    [Fact]
    public void Non_increasing_per_drop_and_negative_single_plot_delta_are_denied_with_diagnostics()
    {
        var noGainProd = FlowerUpgradeProductionConfigReader.Create(NoGainProductionRows.Select(Row).ToArray(), StandardFlowers.Select(Row).ToArray());
        var noGainCosts = FlowerUpgradeCostConfigReader.Create(NoGainCostRows.Select(Row).ToArray());
        var noGain = FlowerUpgradePaybackGuard.Evaluate(noGainProd, noGainCosts, 23001, 1, null);
        Assert.False(noGain.Passed); Assert.Equal("flower-upgrade-no-yield-increment", noGain.Reason); Assert.Equal(1, noGain.CurrentPerDropNet); Assert.Equal(0, noGain.NextPerDropNet); Assert.Null(noGain.SellPrice);
        var slowProduction = FlowerUpgradeProductionConfigReader.Create(SlowProductionRows.Select(Row).ToArray(), StandardFlowers.Select(Row).ToArray());
        var report = FlowerUpgradePaybackGuard.Evaluate(slowProduction, Boundary(80).Costs, 23001, 1, null);
        Assert.False(report.Passed); Assert.Equal("flower-upgrade-payback-unavailable", report.Reason); Assert.Equal(1, report.CurrentPerDropNet); Assert.Equal(3, report.NextPerDropNet);
        Assert.True(report.SinglePlotNetFlowerDeltaPerDay < 0); Assert.Equal(1440, report.WaterNetFlowerDeltaPerDay); Assert.Null(report.SinglePlotPaybackDays); Assert.Null(report.WaterPaybackDays);
    }

    [Fact]
    public void Invalid_settings_missing_cost_tier_or_base_gold_fail_closed_without_payback()
    {
        var levels = StandardLevels.Select(Row).ToArray(); var flowers = StandardFlowers.Select(Row).ToArray();
        var production = FlowerUpgradeProductionConfigReader.Create(levels, flowers); var costs = FlowerUpgradeCostConfigReader.Create(levels);
        var badSettings = FlowerUpgradePaybackGuard.Evaluate(production, costs, 23001, 1, new FlowerUpgradeGuardSettings(MaxPaybackDays: 0));
        Assert.False(badSettings.Passed); Assert.Equal("flower-upgrade-settings-invalid", badSettings.Reason); Assert.Null(badSettings.SellPrice);
        Assert.Equal("flower-upgrade-cost-unavailable", FlowerUpgradePaybackGuard.Evaluate(production, null, 23001, 1, null).Reason);
        Assert.Equal("flower-upgrade-production-config-unavailable", FlowerUpgradePaybackGuard.Evaluate(null, costs, 23001, 1, null).Reason);
        Assert.Equal("flower-upgrade-production-level-missing", FlowerUpgradePaybackGuard.Evaluate(production, costs, 23001, 3, null).Reason);
        Assert.Equal("flower-upgrade-cost-unavailable", FlowerUpgradePaybackGuard.Evaluate(production, costs, 999, 1, null).Reason);
        var noNext = FlowerUpgradeProductionConfigReader.Create(levels.Take(2).ToArray(), flowers);
        Assert.True(noNext.Available); Assert.Equal("flower-upgrade-production-level-missing", FlowerUpgradePaybackGuard.Evaluate(noNext, costs, 23001, 1, null).Reason);
        var noGold = FlowerUpgradeProductionConfigReader.Create(levels, [Row("""{"id":-1}""")]);
        Assert.True(noGold.Available); Assert.Equal("flower-upgrade-base-gold-missing", FlowerUpgradePaybackGuard.Evaluate(noGold, costs, 23001, 1, null).Reason);
    }
}
