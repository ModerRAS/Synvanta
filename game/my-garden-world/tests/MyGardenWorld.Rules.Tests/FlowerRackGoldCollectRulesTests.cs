using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackGoldCollectRulesTests
{
    [Fact]
    public void plan_disabled_never_collects()
    {
        var plan = FlowerRackGoldCollectRules.Plan(new(3), enabled: false);
        Assert.False(plan.CanCollect); Assert.Equal(FlowerRackGoldCollectRules.ReasonDisabled, plan.Reason); Assert.Null(plan.PlannedCollectCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void plan_non_positive_mature_plans_nothing(int mature)
    {
        var plan = FlowerRackGoldCollectRules.Plan(new(mature), enabled: true);
        Assert.False(plan.CanCollect); Assert.Equal(FlowerRackGoldCollectRules.ReasonNoneMature, plan.Reason);
    }

    [Fact]
    public void plan_missing_or_unknown_snapshot_blocks()
    {
        Assert.Equal(FlowerRackGoldCollectRules.ReasonSnapshotMissing, FlowerRackGoldCollectRules.Plan(null, enabled: true).Reason);
        Assert.Equal(FlowerRackGoldCollectRules.ReasonMatureUnknown, FlowerRackGoldCollectRules.Plan(new(null), enabled: true).Reason);
    }

    [Fact]
    public void plan_positive_mature_plans_one_with_bookkeeping_count()
    {
        var plan = FlowerRackGoldCollectRules.Plan(new(2), enabled: true);
        Assert.True(plan.CanCollect); Assert.Equal(FlowerRackGoldCollectRules.ReasonOnePlan, plan.Reason); Assert.Equal(2, plan.PlannedCollectCount);
    }

    [Fact]
    public void receipt_confirms_only_on_gold_up_and_mature_down()
    {
        var r = FlowerRackGoldReceiptRules.Evaluate(100, 112, 2, 0);
        Assert.Equal(FlowerRackGoldReceiptVerdict.Confirmed, r.Verdict);
        Assert.Equal(FlowerRackGoldReceiptRules.ReasonConfirmed, r.Reason);
    }

    [Theory]
    [InlineData(100, 100, 2, 0)]
    [InlineData(100, 99, 2, 0)]
    [InlineData(100, 112, 2, 2)]
    [InlineData(100, 112, 2, -1)]
    public void receipt_partial_or_reversed_evidence_is_indeterminate(long gb, long ga, int mb, int ma)
    {
        Assert.Equal(FlowerRackGoldReceiptVerdict.Indeterminate, FlowerRackGoldReceiptRules.Evaluate(gb, ga, mb, ma).Verdict);
    }

    [Fact]
    public void receipt_unknown_values_are_indeterminate()
    {
        Assert.Equal(FlowerRackGoldReceiptVerdict.Indeterminate, FlowerRackGoldReceiptRules.Evaluate(null, 112, 2, 0).Verdict);
        Assert.Equal(FlowerRackGoldReceiptVerdict.Indeterminate, FlowerRackGoldReceiptRules.Evaluate(100, 112, null, 0).Verdict);
    }

    [Theory]
    [InlineData(-1, 112, 2, 0)]
    [InlineData(100, -1, 2, 0)]
    [InlineData(100, 112, -1, 0)]
    [InlineData(100, 112, 0, -1)]
    public void receipt_negative_counts_are_indeterminate(long gb, long ga, int mb, int ma)
    {
        Assert.Equal(FlowerRackGoldReceiptVerdict.Indeterminate, FlowerRackGoldReceiptRules.Evaluate(gb, ga, mb, ma).Verdict);
    }

    [Fact]
    public void receipt_without_mature_gold_is_failed()
    {
        Assert.Equal(FlowerRackGoldReceiptVerdict.Failed, FlowerRackGoldReceiptRules.Evaluate(100, 112, 0, 0).Verdict);
    }
}