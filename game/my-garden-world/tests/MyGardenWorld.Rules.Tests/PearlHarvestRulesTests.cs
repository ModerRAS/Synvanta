using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHarvestRulesTests
{
    [Fact]
    public void plan_disabled_never_plans()
    {
        var plan = PearlHarvestRules.Plan(new(3), enabled: false);
        Assert.False(plan.CanPlan);
        Assert.Equal(PearlHarvestRules.ReasonDisabled, plan.Reason);
        Assert.Null(plan.PlannedRecvCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void plan_zero_or_negative_can_recv_plans_nothing(int canRecv)
    {
        var plan = PearlHarvestRules.Plan(new(canRecv), enabled: true);
        Assert.False(plan.CanPlan);
        Assert.Equal(PearlHarvestRules.ReasonNoneAvailable, plan.Reason);
    }

    [Fact]
    public void plan_missing_snapshot_and_unknown_can_recv_block()
    {
        Assert.Equal(PearlHarvestRules.ReasonSnapshotMissing, PearlHarvestRules.Plan(null, enabled: true).Reason);
        var unknown = PearlHarvestRules.Plan(new(null), enabled: true);
        Assert.False(unknown.CanPlan);
        Assert.Equal(PearlHarvestRules.ReasonCanRecvUnknown, unknown.Reason);
    }

    [Fact]
    public void plan_positive_can_recv_plans_one_with_bookkeeping_count()
    {
        var plan = PearlHarvestRules.Plan(new(4), enabled: true);
        Assert.True(plan.CanPlan);
        Assert.Equal(PearlHarvestRules.ReasonOnePlan, plan.Reason);
        Assert.Equal(4, plan.PlannedRecvCount);
    }

    [Fact]
    public void receipt_confirms_only_on_strict_decrease()
    {
        var confirmed = PearlHarvestReceiptRules.Evaluate(4, 0);
        Assert.Equal(PearlHarvestReceiptVerdict.Confirmed, confirmed.Verdict);
        Assert.Equal(PearlHarvestReceiptRules.ReasonConfirmed, confirmed.Reason);
        Assert.Equal(PearlHarvestReceiptVerdict.Confirmed, PearlHarvestReceiptRules.Evaluate(4, 1).Verdict);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(4, 5)]
    [InlineData(4, -1)]
    public void receipt_unchanged_increased_or_negative_is_indeterminate(int before, int after)
    {
        Assert.Equal(PearlHarvestReceiptVerdict.Indeterminate, PearlHarvestReceiptRules.Evaluate(before, after).Verdict);
    }

    [Fact]
    public void receipt_unknown_values_are_indeterminate()
    {
        Assert.Equal(PearlHarvestReceiptVerdict.Indeterminate, PearlHarvestReceiptRules.Evaluate(null, 0).Verdict);
        Assert.Equal(PearlHarvestReceiptVerdict.Indeterminate, PearlHarvestReceiptRules.Evaluate(4, null).Verdict);
    }

    [Fact]
    public void receipt_without_anything_to_harvest_is_failed()
    {
        Assert.Equal(PearlHarvestReceiptVerdict.Failed, PearlHarvestReceiptRules.Evaluate(0, 0).Verdict);
        Assert.Equal(PearlHarvestReceiptVerdict.Failed, PearlHarvestReceiptRules.Evaluate(-1, -1).Verdict);
    }
}