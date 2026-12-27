using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeSpendingPrecheckTests
{
    private static readonly string[] CostRows =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1]}""",
    ];
    private static FlowerUpgradeCostProjectionReport Costs()
    {
        var config = FlowerUpgradeCostConfigReader.Create(CostRows.Select(static s => JsonNode.Parse(s)!.AsObject()).ToArray());
        var levels = FlowerCultivateLevelReader.Read(JsonNode.Parse("""{"cultivateTot":{"cultivateMap":{"23001":{"lvl":1},"23002":{"lvl":2}}}}"""));
        return FlowerUpgradeCostProjector.Project(levels, config);
    }
    private static (FlowerUpgradeCostProjectionReport Costs, FlowerUpgradeAffordabilityReport Affordability) Reports(long gold, long elite, bool includeGold = true)
    {
        var costs = Costs();
        var goldText = includeGold ? "\"gld\":" + gold + "," : "";
        var sync = JsonNode.Parse("{\"$usrTot\":{\"data\":{" + goldText + "\"bag\":{\"22001\":" + elite + "}}}}");
        return (costs, FlowerUpgradeAffordabilityProjector.Project(sync, costs));
    }
    private static FlowerUpgradeSpendingPrecheckReport Gate(long gold = 10080, long elite = 11, int run = 0, int today = 0, long spent = 0,
        FlowerUpgradeRejectionCooldown? cooldown = null, long now = 0, string? rawMode = "guard", FlowerUpgradeGuardSettings? settings = null,
        bool includeGold = true, string? whitelistRaw = "23001")
    {
        var (costs, affordability) = Reports(gold, elite, includeGold);
        return FlowerUpgradeSpendingPrecheck.Evaluate(costs, affordability, rawMode, settings, run, today, spent, cooldown, now,
            FlowerUpgradeGuardWhitelistParser.Parse(whitelistRaw));
    }

    [Fact]
    public void Exact_default_reserve_boundaries_pass_only_spending_preconditions_and_do_not_authorize_writes()
    {
        var report = Gate(whitelistRaw: "23001,23002");
        Assert.True(report.Evaluated); Assert.Null(report.Error); Assert.Equal(2, report.Candidates.Count);
        var pass = report.Candidates[0];
        Assert.Equal(FlowerUpgradeAffordabilityStatus.AffordableOnly, pass.Affordability);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, pass.Status); Assert.Equal("flower-upgrade-spending-preconditions-pass", pass.Reason);
        Assert.NotNull(pass.Spending); Assert.True(pass.Spending.Allowed); Assert.Equal(10000, pass.Spending.ProjectedGold); Assert.Equal(10, pass.Spending.ProjectedEssence); Assert.Equal(80, pass.Spending.DailyGoldAfter);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.NotPriced, report.Candidates[1].Status); Assert.Equal("flower-upgrade-cost-missing-for-level", report.Candidates[1].Reason); Assert.Null(report.Candidates[1].Spending);
        Assert.True(FlowerUpgradeSpendingPrecheck.PreflightOnly); Assert.False(FlowerUpgradeSpendingPrecheck.WritesSupported);
    }

    [Fact]
    public void Nominal_affordable_candidates_are_denied_by_reserve_quota_daily_cap_cooldown_and_custom_settings_without_mutation()
    {
        string Denied(FlowerUpgradeSpendingPrecheckReport report) { Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingGateDenied, report.Candidates[0].Status); Assert.False(report.Candidates[0].Spending!.Allowed); return report.Candidates[0].Reason!; }
        Assert.Equal("flower-upgrade-gold-reserve", Denied(Gate(gold: 10079, elite: 100)));
        Assert.Equal("flower-upgrade-essence-reserve", Denied(Gate(gold: 10080, elite: 10)));
        Assert.Equal("flower-upgrade-per-run-limit", Denied(Gate(run: 1)));
        Assert.Equal("flower-upgrade-per-day-limit", Denied(Gate(today: 1)));
        Assert.Equal("flower-upgrade-daily-gold-limit", Denied(Gate(spent: 9921)));
        var dailyBoundary = Gate(spent: 9920);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, dailyBoundary.Candidates[0].Status); Assert.Equal(10000, dailyBoundary.Candidates[0].Spending!.DailyGoldAfter);
        var cooldown = new FlowerUpgradeRejectionCooldown(5000);
        Assert.Equal("flower-upgrade-rejection-cooldown", Denied(Gate(cooldown: cooldown, now: 1000)));
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, Gate(cooldown: cooldown, now: 5000).Candidates[0].Status);
        var relaxed = new FlowerUpgradeGuardSettings(0, 0, 2, 2, 100);
        var custom = Gate(gold: 80, elite: 1, run: 1, today: 1, spent: 20, settings: relaxed);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly, custom.Candidates[0].Status);
        var customSpending = custom.Candidates[0].Spending!;
        Assert.Equal(0, customSpending.ProjectedGold); Assert.Equal(0, customSpending.ProjectedEssence); Assert.Equal(100, customSpending.DailyGoldAfter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_whitelist_is_valid_empty_allowlist_and_denies_all_without_spending_gate(string? raw)
    {
        var parsed = FlowerUpgradeGuardWhitelistParser.Parse(raw);
        Assert.True(parsed.IsValid); Assert.Empty(parsed.FlowerIds); Assert.Null(parsed.Error); Assert.False(parsed.Contains(23001));
        var report = Gate(whitelistRaw: raw);
        Assert.True(report.Evaluated); Assert.All(report.Candidates, static c => { Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, c.Status); Assert.Equal("flower-upgrade-whitelist-empty", c.Reason); Assert.Null(c.Spending); });
        Assert.Equal(2, report.Candidates.Count);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("001")]
    [InlineData("*")]
    [InlineData("all")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.0")]
    [InlineData("23001,")]
    [InlineData("23001,,23002")]
    [InlineData("23001 23002")]
    [InlineData("9223372036854775808")]
    public void Invalid_or_wildcard_tokens_are_rejected_and_never_open_guard(string raw)
    {
        var parsed = FlowerUpgradeGuardWhitelistParser.Parse(raw);
        Assert.False(parsed.IsValid); Assert.Empty(parsed.FlowerIds); Assert.Equal("flower-upgrade-whitelist-invalid", parsed.Error); Assert.False(parsed.Contains(23001));
        var report = Gate(whitelistRaw: raw);
        Assert.False(report.Evaluated); Assert.Equal("flower-upgrade-whitelist-invalid", report.Error); Assert.Empty(report.Candidates);
    }

    [Fact]
    public void Whitelist_accepts_trimmed_positive_ids_deduplicates_in_order_and_matches_exact_members_only()
    {
        var parsed = FlowerUpgradeGuardWhitelistParser.Parse(" 23002, 23001,23002 ");
        Assert.True(parsed.IsValid); Assert.Equal([23002L, 23001L], parsed.FlowerIds); Assert.True(parsed.Contains(23001)); Assert.False(parsed.Contains(23003));
        Assert.True(FlowerUpgradeGuardWhitelistParser.Parse(long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture)).IsValid);
        var report = Gate(gold: 1_000_000, elite: 100, whitelistRaw: "999");
        Assert.True(report.Evaluated); Assert.All(report.Candidates, static c => { Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, c.Status); Assert.Equal("flower-upgrade-whitelist-miss", c.Reason); Assert.Null(c.Spending); });
        var whitelistedSecond = Gate(gold: 1_000_000, elite: 100, whitelistRaw: "23002");
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, whitelistedSecond.Candidates[0].Status); Assert.Equal("flower-upgrade-whitelist-miss", whitelistedSecond.Candidates[0].Reason);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.NotPriced, whitelistedSecond.Candidates[1].Status); Assert.Equal("flower-upgrade-cost-missing-for-level", whitelistedSecond.Candidates[1].Reason);
    }

    [Fact]
    public void Closed_mode_bad_settings_or_counts_unavailable_reports_and_incomplete_balances_never_pass()
    {
        foreach (var raw in new[] { null, "", "0", "true", "GUARD", " guard" })
        {
            var closed = Gate(rawMode: raw); Assert.False(closed.Evaluated); Assert.Equal("flower-upgrade-guard-disabled", closed.Error); Assert.Empty(closed.Candidates);
        }
        var badSettings = Gate(settings: new FlowerUpgradeGuardSettings(MinGold: -1));
        Assert.False(badSettings.Evaluated); Assert.Equal("flower-upgrade-settings-invalid", badSettings.Error); Assert.Empty(badSettings.Candidates);
        Assert.Equal("flower-upgrade-input-invalid", Gate(run: -1).Error);
        Assert.Equal("flower-upgrade-input-invalid", Gate(today: -1).Error);
        Assert.Equal("flower-upgrade-input-invalid", Gate(spent: -1).Error);
        var tooLittle = Gate(gold: 10, elite: 11);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.NominalAffordabilityFailed, tooLittle.Candidates[0].Status); Assert.Null(tooLittle.Candidates[0].Spending); Assert.Equal("flower-upgrade-nominal-gold-insufficient", tooLittle.Candidates[0].Reason);
        var unknown = Gate(gold: 0, elite: 11, includeGold: false);
        Assert.Equal(FlowerUpgradeSpendingPrecheckStatus.BalanceUnknown, unknown.Candidates[0].Status); Assert.Null(unknown.Candidates[0].Spending); Assert.Equal("flower-upgrade-gold-balance-unknown", unknown.Candidates[0].Reason);
        var (costs, _) = Reports(10080, 11);
        var noAffordability = FlowerUpgradeSpendingPrecheck.Evaluate(costs, null, "guard", null, 0, 0, 0);
        Assert.False(noAffordability.Evaluated); Assert.Equal("flower-upgrade-affordability-unavailable", noAffordability.Error); Assert.Empty(noAffordability.Candidates);
    }
}
