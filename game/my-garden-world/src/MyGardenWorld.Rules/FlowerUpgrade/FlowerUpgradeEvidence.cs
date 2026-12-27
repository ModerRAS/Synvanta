namespace MyGardenWorld.Rules.FlowerUpgrade;

public enum FlowerUpgradeEvidenceKind
{
    Unavailable = 0,
    ConfirmedLevelIncrease = 1,
    DeductionsWithoutLevelIncrease = 2,
    LevelRegressed = 3,
    NotObserved = 4,
}

/// <summary>Pure before/after numeric comparison. Only an authoritative level rise confirms; deductions are collateral.</summary>
public sealed record FlowerUpgradeEvidence(
    bool Confirmed,
    FlowerUpgradeEvidenceKind Kind,
    string Reason,
    long LevelDelta,
    long? GoldDelta,
    long? EssenceDelta,
    bool GoldDeductionMeetsCost,
    bool EssenceDeductionMeetsCost)
{
    public bool DeductionMeetsCost => GoldDeductionMeetsCost || EssenceDeductionMeetsCost;
}

public static class FlowerUpgradeEvidenceEvaluator
{
    public static FlowerUpgradeEvidence Evaluate(int beforeLevel, int afterLevel, long? beforeGold, long? afterGold,
        long? beforeEssence, long? afterEssence, FlowerUpgradeCostRow? cost)
    {
        if (beforeLevel <= 0 || afterLevel <= 0 || cost is null || cost.FlowerId <= 0 || cost.CurrentLevel < 1
            || cost.GoldCost <= 0 || cost.EliteItemId <= 0 || cost.EliteCost <= 0)
            return Unavailable();
        var levelDelta = (long)afterLevel - beforeLevel;
        var goldDelta = KnownNonNegative(beforeGold) && KnownNonNegative(afterGold) ? beforeGold - afterGold : null;
        var essenceDelta = KnownNonNegative(beforeEssence) && KnownNonNegative(afterEssence) ? beforeEssence - afterEssence : null;
        var goldMeets = goldDelta >= cost.GoldCost;
        var essenceMeets = essenceDelta >= cost.EliteCost;
        if (levelDelta > 0)
            return new(true, FlowerUpgradeEvidenceKind.ConfirmedLevelIncrease, "flower-upgrade-level-increased", levelDelta,
                goldDelta, essenceDelta, goldMeets, essenceMeets);
        if (levelDelta < 0)
            return new(false, FlowerUpgradeEvidenceKind.LevelRegressed, "flower-upgrade-level-regressed", levelDelta,
                goldDelta, essenceDelta, goldMeets, essenceMeets);
        if (goldMeets || essenceMeets)
            return new(false, FlowerUpgradeEvidenceKind.DeductionsWithoutLevelIncrease, "flower-upgrade-deductions-without-level-increase",
                0, goldDelta, essenceDelta, goldMeets, essenceMeets);
        return new(false, FlowerUpgradeEvidenceKind.NotObserved, "flower-upgrade-no-level-or-cost-deduction-evidence", 0,
            goldDelta, essenceDelta, goldMeets, essenceMeets);
    }

    private static bool KnownNonNegative(long? value) => value is >= 0;
    private static FlowerUpgradeEvidence Unavailable() =>
        new(false, FlowerUpgradeEvidenceKind.Unavailable, "flower-upgrade-evidence-input-invalid", 0, null, null, false, false);
}
