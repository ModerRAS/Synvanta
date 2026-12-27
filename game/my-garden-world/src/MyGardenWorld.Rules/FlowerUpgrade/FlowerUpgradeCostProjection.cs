namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeCostStatus
{
    UpgradableCostResolved = 1,
    MaxLevelReached = 2,
    LevelOutsideConfiguredMaximum = 3,
    CostMissing = 4,
}

/// <summary>Cost lookup only. No balance, inventory, whitelist, yield, payback, guard, or write eligibility.</summary>
public sealed record FlowerUpgradeCostCandidate(
    long FlowerId,
    long CurrentLevel,
    FlowerUpgradeCostRow? Cost,
    FlowerUpgradeCostStatus Status,
    string? Reason);

public sealed record FlowerUpgradeCostProjectionReport(
    bool CostsProjectable,
    string? Error,
    IReadOnlyList<FlowerUpgradeCostCandidate> Candidates,
    IReadOnlyList<string> MapIssues);

/// <summary>Joins healthy authoritative cultivate levels to exact configured upgrade costs without fallback.</summary>
public static class FlowerUpgradeCostProjector
{
    public static FlowerUpgradeCostProjectionReport Project(FlowerCultivateMapReport? levels, FlowerUpgradeCostConfig? costs)
    {
        if (levels is null || !levels.MapKnown) return Unavailable(levels?.Error ?? "flower-upgrade-cultivate-map-unavailable");
        if (costs is null || !costs.Available) return Unavailable(costs?.Error ?? "flower-cost-config-unavailable");
        var candidates = new List<FlowerUpgradeCostCandidate>(levels.Flowers.Count);
        foreach (var flower in levels.Flowers)
        {
            if (flower.Level > costs.MaxLevel)
            {
                candidates.Add(new(flower.FlowerId, flower.Level, null, FlowerUpgradeCostStatus.LevelOutsideConfiguredMaximum,
                    "flower-upgrade-level-outside-configured-maximum"));
            }
            else if (flower.Level == costs.MaxLevel)
            {
                candidates.Add(new(flower.FlowerId, flower.Level, null, FlowerUpgradeCostStatus.MaxLevelReached,
                    "flower-upgrade-max-level-reached"));
            }
            else if (costs.TryGetUpgradeCost(flower.FlowerId, (int)flower.Level, out var cost) && cost is not null)
            {
                candidates.Add(new(flower.FlowerId, flower.Level, cost, FlowerUpgradeCostStatus.UpgradableCostResolved, null));
            }
            else
            {
                candidates.Add(new(flower.FlowerId, flower.Level, null, FlowerUpgradeCostStatus.CostMissing,
                    "flower-upgrade-cost-missing-for-level"));
            }
        }
        return new(true, null, candidates.AsReadOnly(), levels.Issues.ToArray());
    }

    private static FlowerUpgradeCostProjectionReport Unavailable(string error) =>
        new(false, error, Array.Empty<FlowerUpgradeCostCandidate>(), Array.Empty<string>());
}
