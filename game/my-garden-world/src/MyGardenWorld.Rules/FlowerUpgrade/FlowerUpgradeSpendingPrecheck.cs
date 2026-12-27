namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeSpendingPrecheckStatus
{
    WhitelistDenied = 6,
    NotPriced = 1,
    BalanceUnknown = 2,
    NominalAffordabilityFailed = 3,
    SpendingGateDenied = 4,
    SpendingPreconditionsPassOnly = 5,
}

/// <summary>Result of only reserve/quota/cooldown preconditions. Missing whitelist/yield/payback/durability checks.</summary>
public sealed record FlowerUpgradeSpendingPrecheckCandidate(
    long FlowerId,
    long CurrentLevel,
    FlowerUpgradeAffordabilityStatus Affordability,
    FlowerUpgradeSpendingPrecheckStatus Status,
    string? Reason,
    FlowerUpgradeSpendingDecision? Spending);

public sealed record FlowerUpgradeSpendingPrecheckReport(
    bool Evaluated,
    string? Error,
    IReadOnlyList<FlowerUpgradeSpendingPrecheckCandidate> Candidates,
    IReadOnlyList<string> MapIssues);

/// <summary>Read-only composition of nominal affordability with the partial spending gate. Never mutates counters or cooldown.</summary>
public static class FlowerUpgradeSpendingPrecheck
{
    public const bool PreflightOnly = true;
    public const bool WritesSupported = false;

    public static FlowerUpgradeSpendingPrecheckReport Evaluate(
        FlowerUpgradeCostProjectionReport? costs,
        FlowerUpgradeAffordabilityReport? affordability,
        string? rawMode,
        FlowerUpgradeGuardSettings? settings,
        int upgradesThisRun,
        int upgradesToday,
        long goldSpentToday,
        FlowerUpgradeRejectionCooldown? cooldown = null,
        long nowUnixMs = 0,
        FlowerUpgradeGuardWhitelist? whitelist = null)
    {
        if (costs is null || !costs.CostsProjectable) return Unavailable(costs?.Error ?? "flower-upgrade-cost-projection-unavailable");
        if (affordability is null || !affordability.Evaluated) return Unavailable(affordability?.Error ?? "flower-upgrade-affordability-unavailable");
        settings ??= FlowerUpgradeGuardSettings.Default;
        if (FlowerUpgradeSpendingGate.ParseMode(rawMode) != FlowerUpgradeMode.Guard) return Unavailable("flower-upgrade-guard-disabled");
        if (!settings.IsValid) return Unavailable("flower-upgrade-settings-invalid");
        if (upgradesThisRun < 0 || upgradesToday < 0 || goldSpentToday < 0) return Unavailable("flower-upgrade-input-invalid");
        if (whitelist is null || !whitelist.IsValid) return Unavailable("flower-upgrade-whitelist-invalid");
        var mapIssues = affordability.MapIssues.ToArray();
        if (whitelist.FlowerIds.Count == 0)
            return new(true, null, affordability.Candidates.Select(candidate => new FlowerUpgradeSpendingPrecheckCandidate(
                candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied,
                "flower-upgrade-whitelist-empty", null)).ToArray(), mapIssues);
        var costsByKey = new Dictionary<(long, long), FlowerUpgradeCostRow>();
        foreach (var candidate in costs.Candidates)
            if (candidate.Status == FlowerUpgradeCostStatus.UpgradableCostResolved && candidate.Cost is not null)
                costsByKey[(candidate.FlowerId, candidate.CurrentLevel)] = candidate.Cost;
        var results = new List<FlowerUpgradeSpendingPrecheckCandidate>(affordability.Candidates.Count);
        foreach (var candidate in affordability.Candidates)
        {
            if (!whitelist.Contains(candidate.FlowerId))
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.WhitelistDenied, "flower-upgrade-whitelist-miss", null));
                continue;
            }
            if (candidate.Status == FlowerUpgradeAffordabilityStatus.NotPriced)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.NotPriced, candidate.Reason, null));
                continue;
            }
            if (candidate.Status == FlowerUpgradeAffordabilityStatus.BalanceUnknown)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.BalanceUnknown, candidate.Reason, null));
                continue;
            }
            if (candidate.Status != FlowerUpgradeAffordabilityStatus.AffordableOnly)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.NominalAffordabilityFailed, candidate.Reason, null));
                continue;
            }
            if (!costsByKey.TryGetValue((candidate.FlowerId, candidate.CurrentLevel), out var cost)
                || candidate.GoldBalance is not { } gold || candidate.EliteBalance is not { } elite)
            {
                results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status, FlowerUpgradeSpendingPrecheckStatus.SpendingGateDenied,
                    "flower-upgrade-cost-or-balance-reconciliation-failed", null));
                continue;
            }
            var decision = FlowerUpgradeSpendingGate.EvaluateWithCooldown(rawMode, settings, gold, elite, cost.GoldCost, cost.EliteCost,
                upgradesThisRun, upgradesToday, goldSpentToday, cooldown, nowUnixMs);
            results.Add(new(candidate.FlowerId, candidate.CurrentLevel, candidate.Status,
                decision.Allowed ? FlowerUpgradeSpendingPrecheckStatus.SpendingPreconditionsPassOnly : FlowerUpgradeSpendingPrecheckStatus.SpendingGateDenied,
                decision.Reason, decision));
        }
        return new(true, null, results.AsReadOnly(), mapIssues);
    }

    private static FlowerUpgradeSpendingPrecheckReport Unavailable(string error) =>
        new(false, error, Array.Empty<FlowerUpgradeSpendingPrecheckCandidate>(), Array.Empty<string>());
}
