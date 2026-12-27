using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeAffordabilityStatus
{
    NotPriced = 0,
    BalanceUnknown = 1,
    InsufficientGold = 2,
    InsufficientElite = 3,
    InsufficientGoldAndElite = 4,
    AffordableOnly = 5,
}

/// <summary>Raw nominal-price affordability only: no guard reserve, quota, cooldown, whitelist, yield, or write permit.</summary>
public sealed record FlowerUpgradeAffordabilityCandidate(
    long FlowerId,
    long CurrentLevel,
    FlowerUpgradeCostStatus CostStatus,
    FlowerUpgradeAffordabilityStatus Status,
    string? Reason,
    long? GoldBalance,
    long? EliteBalance,
    bool GoldKnown,
    bool EliteKnown);

public sealed record FlowerUpgradeAffordabilityReport(
    bool Evaluated,
    string? Error,
    IReadOnlyList<FlowerUpgradeAffordabilityCandidate> Candidates,
    IReadOnlyList<string> MapIssues);

public static class FlowerUpgradeAffordabilityProjector
{
    public static FlowerUpgradeAffordabilityReport Project(JsonNode? syncValue, FlowerUpgradeCostProjectionReport? costs)
    {
        if (costs is null || !costs.CostsProjectable) return Unavailable(costs?.Error ?? "flower-upgrade-cost-projection-unavailable");
        var ids = costs.Candidates.Where(static c => c.Status == FlowerUpgradeCostStatus.UpgradableCostResolved && c.Cost is not null)
            .Select(static c => c.Cost!.EliteItemId).Distinct().Order().ToArray();
        return Project(costs, FlowerUpgradeInventoryReader.Read(syncValue, ids));
    }

    public static FlowerUpgradeAffordabilityReport Project(FlowerUpgradeCostProjectionReport? costs, FlowerUpgradeInventoryReport? inventory)
    {
        if (costs is null || !costs.CostsProjectable) return Unavailable(costs?.Error ?? "flower-upgrade-cost-projection-unavailable");
        if (inventory is null) return Unavailable("flower-upgrade-inventory-unavailable");
        if (inventory.RequestError == "flower-upgrade-item-id-invalid") return Unavailable(inventory.RequestError);
        var results = new List<FlowerUpgradeAffordabilityCandidate>(costs.Candidates.Count);
        foreach (var candidate in costs.Candidates)
        {
            var goldBalance = inventory.GoldKnown ? inventory.Gold : null;
            if (candidate.Status != FlowerUpgradeCostStatus.UpgradableCostResolved || candidate.Cost is null)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeAffordabilityStatus.NotPriced,
                    candidate.Reason ?? "flower-upgrade-cost-not-resolved", goldBalance, null, inventory.GoldKnown, false));
                continue;
            }
            var cost = candidate.Cost;
            var eliteKnown = inventory.BagKnown && inventory.ItemCounts.TryGetValue(cost.EliteItemId, out _);
            long? eliteBalance = eliteKnown ? inventory.ItemCounts[cost.EliteItemId] : null;
            if (!inventory.GoldKnown || !eliteKnown)
            {
                var reason = !inventory.GoldKnown && !eliteKnown ? "flower-upgrade-gold-and-elite-balance-unknown"
                    : !inventory.GoldKnown ? "flower-upgrade-gold-balance-unknown" : "flower-upgrade-elite-balance-unknown";
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeAffordabilityStatus.BalanceUnknown,
                    reason, goldBalance, eliteBalance, inventory.GoldKnown, eliteKnown));
                continue;
            }
            var goldShort = inventory.Gold!.Value < cost.GoldCost;
            var eliteShort = eliteBalance!.Value < cost.EliteCost;
            var status = goldShort && eliteShort ? FlowerUpgradeAffordabilityStatus.InsufficientGoldAndElite
                : goldShort ? FlowerUpgradeAffordabilityStatus.InsufficientGold
                : eliteShort ? FlowerUpgradeAffordabilityStatus.InsufficientElite
                : FlowerUpgradeAffordabilityStatus.AffordableOnly;
            var denyReason = status switch
            {
                FlowerUpgradeAffordabilityStatus.InsufficientGold => "flower-upgrade-nominal-gold-insufficient",
                FlowerUpgradeAffordabilityStatus.InsufficientElite => "flower-upgrade-nominal-elite-insufficient",
                FlowerUpgradeAffordabilityStatus.InsufficientGoldAndElite => "flower-upgrade-nominal-gold-and-elite-insufficient",
                _ => null,
            };
            results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, status, denyReason, inventory.Gold, eliteBalance, true, true));
        }
        return new(true, null, results.AsReadOnly(), costs.MapIssues.ToArray());
    }

    private static FlowerUpgradeAffordabilityReport Unavailable(string error) =>
        new(false, error, Array.Empty<FlowerUpgradeAffordabilityCandidate>(), Array.Empty<string>());
}
