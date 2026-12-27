using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeEvidenceTests
{
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    [Fact]
    public void Only_positive_level_increase_confirms_and_does_not_require_balance_fields()
    {
        var one = FlowerUpgradeEvidenceEvaluator.Evaluate(1, 2, null, null, null, null, Cost);
        Assert.True(one.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.ConfirmedLevelIncrease, one.Kind); Assert.Equal("flower-upgrade-level-increased", one.Reason);
        Assert.Equal(1, one.LevelDelta); Assert.Null(one.GoldDelta); Assert.Null(one.EssenceDelta); Assert.False(one.DeductionMeetsCost);
        var two = FlowerUpgradeEvidenceEvaluator.Evaluate(1, 3, 100, 20, 3, 2, Cost);
        Assert.True(two.Confirmed); Assert.Equal(2, two.LevelDelta); Assert.Equal(80, two.GoldDelta); Assert.Equal(1, two.EssenceDelta); Assert.True(two.GoldDeductionMeetsCost); Assert.True(two.EssenceDeductionMeetsCost);
    }

    [Fact]
    public void Deductions_without_level_increase_are_only_collateral_and_never_success_even_if_greater_or_unrelated()
    {
        var exactGold = FlowerUpgradeEvidenceEvaluator.Evaluate(4, 4, 100, 20, 5, 5, Cost);
        Assert.False(exactGold.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.DeductionsWithoutLevelIncrease, exactGold.Kind); Assert.Equal("flower-upgrade-deductions-without-level-increase", exactGold.Reason);
        Assert.True(exactGold.GoldDeductionMeetsCost); Assert.False(exactGold.EssenceDeductionMeetsCost); Assert.Equal(80, exactGold.GoldDelta); Assert.Equal(0, exactGold.EssenceDelta);
        var largerUnrelated = FlowerUpgradeEvidenceEvaluator.Evaluate(4, 4, 100, 0, 5, 5, Cost);
        Assert.False(largerUnrelated.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.DeductionsWithoutLevelIncrease, largerUnrelated.Kind); Assert.True(largerUnrelated.GoldDeductionMeetsCost); Assert.Equal(100, largerUnrelated.GoldDelta);
        var essence = FlowerUpgradeEvidenceEvaluator.Evaluate(4, 4, null, 50, 3, 2, Cost);
        Assert.False(essence.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.DeductionsWithoutLevelIncrease, essence.Kind); Assert.Null(essence.GoldDelta); Assert.False(essence.GoldDeductionMeetsCost); Assert.True(essence.EssenceDeductionMeetsCost);
    }

    [Fact]
    public void Insufficient_unknown_or_nonnegative_invalid_balance_values_cannot_create_confirmation()
    {
        var below = FlowerUpgradeEvidenceEvaluator.Evaluate(2, 2, 100, 21, 3, 3, Cost);
        Assert.False(below.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.NotObserved, below.Kind); Assert.Equal(79, below.GoldDelta); Assert.Equal(0, below.EssenceDelta); Assert.False(below.DeductionMeetsCost);
        var unknown = FlowerUpgradeEvidenceEvaluator.Evaluate(2, 2, 100, null, 3, null, Cost);
        Assert.Equal(FlowerUpgradeEvidenceKind.NotObserved, unknown.Kind); Assert.Null(unknown.GoldDelta); Assert.Null(unknown.EssenceDelta);
        var bad = FlowerUpgradeEvidenceEvaluator.Evaluate(2, 2, -1, 20, 3, 3, Cost);
        Assert.Equal(FlowerUpgradeEvidenceKind.NotObserved, bad.Kind); Assert.Null(bad.GoldDelta); Assert.False(bad.DeductionMeetsCost);
    }

    [Fact]
    public void Level_regression_is_denied_even_with_large_deductions_and_invalid_inputs_are_unavailable()
    {
        var regressed = FlowerUpgradeEvidenceEvaluator.Evaluate(5, 4, 100, 0, 3, 2, Cost);
        Assert.False(regressed.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.LevelRegressed, regressed.Kind); Assert.Equal("flower-upgrade-level-regressed", regressed.Reason); Assert.Equal(-1, regressed.LevelDelta); Assert.True(regressed.DeductionMeetsCost);
        foreach (var evidence in new[]
        {
            FlowerUpgradeEvidenceEvaluator.Evaluate(0, 1, null, null, null, null, Cost),
            FlowerUpgradeEvidenceEvaluator.Evaluate(1, 0, null, null, null, null, Cost),
            FlowerUpgradeEvidenceEvaluator.Evaluate(1, 2, null, null, null, null, null),
            FlowerUpgradeEvidenceEvaluator.Evaluate(1, 2, null, null, null, null, Cost with { GoldCost = 0 }),
        })
        {
            Assert.False(evidence.Confirmed); Assert.Equal(FlowerUpgradeEvidenceKind.Unavailable, evidence.Kind); Assert.Equal("flower-upgrade-evidence-input-invalid", evidence.Reason); Assert.Null(evidence.GoldDelta);
        }
    }
}
