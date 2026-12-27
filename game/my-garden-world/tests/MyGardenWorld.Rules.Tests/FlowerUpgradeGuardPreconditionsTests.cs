using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeGuardPreconditionsTests
{
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private static readonly string[] Levels =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":2,"frequencys":2,"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cropGets":5,"frequencys":5,"cd":50}""",
    ];
    private static readonly string[] Flowers = ["""{"id":-1}""", """{"id":23001,"gld":18}"""];
    private const string Plenty = """{"$usrTot":{"data":{"gld":20000,"bag":{"23001":1,"22001":20}}}}""";
    private static readonly FlowerUpgradeCostConfig Costs = FlowerUpgradeCostConfigReader.Create(Levels.Select(Row).ToArray());
    private static readonly FlowerUpgradeProductionConfig Production = FlowerUpgradeProductionConfigReader.Create(Levels.Select(Row).ToArray(), Flowers.Select(Row).ToArray());
    private static FlowerUpgradeGuardPreconditionReport Eval(string sync = Plenty, string? mode = "guard", string whitelist = "23001",
        FlowerUpgradeProductionConfig? production = null, FlowerUpgradeGuardSettings? settings = null, int run = 0, long spent = 0) =>
        FlowerUpgradeGuardPreconditions.Evaluate(JsonNode.Parse(sync), FlowerCultivateLevelReader.Read(JsonNode.Parse("""{"cultivateTot":{"cultivateMap":{"23001":{"lvl":1}}}}""")),
            Costs, production ?? Production, mode, settings, FlowerUpgradeGuardWhitelistParser.Parse(whitelist), run, 0, spent, null, 0);

    [Fact]
    public void All_implemented_preconditions_passing_is_only_a_readonly_pass_and_not_a_write_permission()
    {
        var report = Eval();
        Assert.True(report.Evaluated); Assert.Null(report.Error); var c = Assert.Single(report.Candidates);
        Assert.True(c.Passed); Assert.Equal("flower-upgrade-preconditions-pass", c.Reason); Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, c.SpendingStatus);
        Assert.NotNull(c.Planting); Assert.True(c.Planting.Passed); Assert.Equal(1, c.Planting.StockCount);
        Assert.NotNull(c.Payback); Assert.True(c.Payback.Passed); Assert.Equal(9, c.Payback.SellPrice);
        Assert.True(FlowerUpgradeGuardPreconditions.PreflightOnly); Assert.False(FlowerUpgradeGuardPreconditions.WritesSupported);
    }

    [Fact]
    public void Failing_whitelist_mode_reserve_or_inventory_prevents_later_checks_and_never_passes()
    {
        var whitelist = Eval(whitelist: "999"); var denied = Assert.Single(whitelist.Candidates);
        Assert.False(denied.Passed); Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, denied.SpendingStatus); Assert.Equal("flower-upgrade-whitelist-miss", denied.Reason); Assert.Null(denied.Planting); Assert.Null(denied.Payback);
        var closed = Eval(mode: "0"); Assert.False(closed.Evaluated); Assert.Equal("flower-upgrade-guard-disabled", closed.Error); Assert.Empty(closed.Candidates);
        var reserve = Eval("""{"$usrTot":{"data":{"gld":10079,"bag":{"23001":1,"22001":20}}}}"""); var r = Assert.Single(reserve.Candidates);
        Assert.False(r.Passed); Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingGateDenied, r.SpendingStatus); Assert.Equal("flower-upgrade-gold-reserve", r.Reason); Assert.Null(r.Planting); Assert.Null(r.Payback);
        var unknownBalance = Eval("""{"$usrTot":{"data":{"gld":-1,"bag":{"23001":1,"22001":20}}}}"""); var u = Assert.Single(unknownBalance.Candidates);
        Assert.False(u.Passed); Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.BalanceUnknown, u.SpendingStatus); Assert.Null(u.Payback);
    }

    [Fact]
    public void Passing_spending_then_failing_stock_planted_or_payback_blocks_with_the_component_reason()
    {
        var noStock = Eval("""{"$usrTot":{"data":{"gld":20000,"bag":{"22001":20}}}}"""); var s = Assert.Single(noStock.Candidates);
        Assert.False(s.Passed); Assert.Equal("flower-upgrade-stock-unknown", s.Reason); Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, s.SpendingStatus);
        Assert.NotNull(s.Planting); Assert.False(s.Planting.Passed); Assert.NotNull(s.Payback); Assert.True(s.Payback.Passed);
        var noNextGain = Levels.ToArray(); noNextGain[2] = """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":1,"frequencys":1,"cd":55}""";
        var weak = FlowerUpgradeProductionConfigReader.Create(noNextGain.Select(Row).ToArray(), Flowers.Select(Row).ToArray()); Assert.True(weak.Available);
        var p = Assert.Single(Eval(production: weak).Candidates);
        Assert.False(p.Passed); Assert.Equal("flower-upgrade-no-yield-increment", p.Reason); Assert.True(p.Planting!.Passed); Assert.False(p.Payback!.Passed);
        var missingProdBag = Eval(production: null); // null optional falls back to valid production; explicit unavailable is checked below.
        Assert.True(missingProdBag.Candidates[0].Passed);
        var invalidProd = FlowerUpgradeProductionConfigReader.Load(null);
        var q = Assert.Single(Eval(production: invalidProd).Candidates);
        Assert.False(q.Passed); Assert.Equal("flower-upgrade-production-config-unavailable", q.Reason); Assert.True(q.Planting!.Passed); Assert.False(q.Payback!.Passed);
    }
}
