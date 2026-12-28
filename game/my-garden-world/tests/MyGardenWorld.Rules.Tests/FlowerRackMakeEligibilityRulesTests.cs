using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackMakeEligibilityRulesTests
{
    private static readonly long[] Allowed = [301722, 300206];
    private static FlowerRackMakeRequest Req(long artId = 301722, params (long id, long req)[] recipe) =>
        new(artId, recipe.Select(r => new FlowerRackMaterialCost(r.id, r.req)).ToArray());

    [Fact]
    public void disabled_never_makes()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(false, Allowed, new Dictionary<long, long> { [1] = 10 }, new Dictionary<long, long>(), Req(301722, (1, 2)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonDisabled, r.Reason);
    }

    [Fact]
    public void target_outside_allow_list_blocked()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 10 }, new Dictionary<long, long>(), Req(999999, (1, 2)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonTargetNotAllowed, r.Reason);
    }

    [Fact]
    public void empty_recipe_blocked()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long>(), new Dictionary<long, long>(), Req(301722), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonRecipeMissing, r.Reason);
    }

    [Fact]
    public void unknown_order_demand_fails_closed()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 10 }, new Dictionary<long, long>(), Req(301722, (1, 2)), orderDemandKnown: false);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonOrderDemandUnknown, r.Reason);
    }

    [Fact]
    public void inventory_exactly_equal_to_full_order_demand_starves()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 5 }, new Dictionary<long, long> { [1] = 5 }, Req(301722, (1, 1)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonOrderPressure, r.Reason);
    }

    [Fact]
    public void inventory_below_recipe_is_shortage_not_pressure()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 1 }, new Dictionary<long, long>(), Req(301722, (1, 2)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonMaterialShortage, r.Reason);
    }

    [Fact]
    public void missing_material_counts_as_zero_stock()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long>(), new Dictionary<long, long>(), Req(301722, (1, 1)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonMaterialShortage, r.Reason);
    }

    [Fact]
    public void residual_above_full_demand_is_eligible()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 7, [2] = 3 }, new Dictionary<long, long> { [1] = 5, [2] = 1 }, Req(301722, (1, 2), (2, 2)), true);
        Assert.True(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonEligible, r.Reason);
    }

    [Fact]
    public void duplicate_recipe_material_is_invalid()
    {
        var r = FlowerRackMakeEligibilityRules.Evaluate(true, Allowed, new Dictionary<long, long> { [1] = 10 }, new Dictionary<long, long>(), Req(301722, (1, 1), (1, 1)), true);
        Assert.False(r.CanMake); Assert.Equal(FlowerRackMakeEligibilityRules.ReasonInvalidInput, r.Reason);
    }

    [Fact]
    public void double_gold_window_gates()
    {
        Assert.Equal(FlowerRackDoubleGoldWindowRules.ReasonDisabled, FlowerRackDoubleGoldWindowRules.Evaluate(false, true, 120_000).Reason);
        Assert.Equal(FlowerRackDoubleGoldWindowRules.ReasonTimeUntrusted, FlowerRackDoubleGoldWindowRules.Evaluate(true, false, 120_000).Reason);
        Assert.Equal(FlowerRackDoubleGoldWindowRules.ReasonBelowMinimum, FlowerRackDoubleGoldWindowRules.Evaluate(true, true, 59_999).Reason);
        Assert.Equal(FlowerRackDoubleGoldWindowRules.ReasonInvalidInput, FlowerRackDoubleGoldWindowRules.Evaluate(true, true, -1).Reason);
        var open = FlowerRackDoubleGoldWindowRules.Evaluate(true, true, 60_000);
        Assert.True(open.CanUseDoubleGold); Assert.Equal(FlowerRackDoubleGoldWindowRules.ReasonOpen, open.Reason);
    }
}