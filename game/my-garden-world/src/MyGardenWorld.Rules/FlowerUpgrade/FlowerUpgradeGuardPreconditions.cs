using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.FlowerUpgrade;

public sealed record FlowerUpgradeGuardPreconditionCandidate(
    long FlowerId,
    long CurrentLevel,
    bool Passed,
    string Reason,
    FlowerUpgradeSpendingPrecheckStatus SpendingStatus,
    FlowerUpgradePlantingGuardReport? Planting,
    FlowerUpgradePaybackReport? Payback);

public sealed record FlowerUpgradeGuardPreconditionReport(
    bool Evaluated,
    string? Error,
    IReadOnlyList<FlowerUpgradeGuardPreconditionCandidate> Candidates,
    IReadOnlyList<string> MapIssues);

/// <summary>Conjunction of implemented read-only preconditions. Does not choose/dispatch or persist an intent.</summary>
public static class FlowerUpgradeGuardPreconditions
{
    public const bool PreflightOnly = true;
    public const bool WritesSupported = false;

    public static FlowerUpgradeGuardPreconditionReport Evaluate(JsonNode? syncValue, FlowerCultivateMapReport? levels,
        FlowerUpgradeCostConfig? costConfig, FlowerUpgradeProductionConfig? productionConfig, string? rawMode,
        FlowerUpgradeGuardSettings? settings, FlowerUpgradeGuardWhitelist? whitelist, int upgradesThisRun, int upgradesToday,
        long goldSpentToday, FlowerUpgradeRejectionCooldown? cooldown = null, long nowUnixMs = 0)
    {
        var costs = FlowerUpgradeCostProjector.Project(levels, costConfig);
        if (!costs.CostsProjectable) return Unavailable(costs.Error ?? "flower-upgrade-cost-projection-unavailable");
        var affordability = FlowerUpgradeAffordabilityProjector.Project(syncValue, costs);
        if (!affordability.Evaluated) return Unavailable(affordability.Error ?? "flower-upgrade-affordability-unavailable");
        var spending = FlowerUpgradeSpendingPrecheck.Evaluate(costs, affordability, rawMode, settings, upgradesThisRun, upgradesToday,
            goldSpentToday, cooldown, nowUnixMs, whitelist);
        if (!spending.Evaluated) return Unavailable(spending.Error ?? "flower-upgrade-spending-precheck-unavailable");
        var results = new List<FlowerUpgradeGuardPreconditionCandidate>(spending.Candidates.Count);
        foreach (var candidate in spending.Candidates)
        {
            if (candidate.Status != FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, false, candidate.Reason ?? "flower-upgrade-spending-preconditions-not-passed",
                    candidate.Status, null, null));
                continue;
            }
            var planting = FlowerUpgradePlantingGuard.Evaluate(syncValue, candidate.FlowerId, candidate.CurrentLevel);
            var payback = FlowerUpgradePaybackGuard.Evaluate(productionConfig, costConfig, candidate.FlowerId, (int)candidate.CurrentLevel, settings);
            var passed = planting.Passed && payback.Passed;
            var reason = !planting.Passed ? planting.Reason : !payback.Passed ? payback.Reason : "flower-upgrade-preconditions-pass";
            results.Add(new(candidate.FlowerId, candidate.CurrentLevel, passed, reason, candidate.Status, planting, payback));
        }
        return new(true, null, results.AsReadOnly(), spending.MapIssues.ToArray());
    }

    private static FlowerUpgradeGuardPreconditionReport Unavailable(string error) =>
        new(false, error, Array.Empty<FlowerUpgradeGuardPreconditionCandidate>(), Array.Empty<string>());
}
