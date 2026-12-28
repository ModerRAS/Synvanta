using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHireBudgetRulesTests
{
    [Fact]
    public void Unknown_item_count_is_blocked()
    {
        var decision = PearlHireBudgetRules.Evaluate(null, 5, 4, 0);
        Assert.False(decision.Allowed);
        Assert.Equal(PearlHireBudgetRules.ReasonItemCountUnknown, decision.Reason);
        Assert.Null(decision.RemainingHiresThisCycle);
    }

    [Fact]
    public void Item_count_at_or_below_reserve_is_blocked()
    {
        Assert.Equal(PearlHireBudgetRules.ReasonBelowReserve,
            PearlHireBudgetRules.Evaluate(5, 5, 4, 0).Reason);
        Assert.Equal(PearlHireBudgetRules.ReasonBelowReserve,
            PearlHireBudgetRules.Evaluate(3, 5, 4, 0).Reason);
    }

    [Fact]
    public void Item_count_above_reserve_allows_one_plan_with_remaining()
    {
        var decision = PearlHireBudgetRules.Evaluate(10, 5, 4, 1);
        Assert.True(decision.Allowed);
        Assert.Equal(PearlHireBudgetRules.ReasonAllowed, decision.Reason);
        Assert.Equal(3, decision.RemainingHiresThisCycle);
        Assert.Equal(5, decision.HireItemCountAboveReserve);
    }

    [Fact]
    public void Cycle_limit_reached_is_blocked()
    {
        Assert.Equal(PearlHireBudgetRules.ReasonCycleLimitReached,
            PearlHireBudgetRules.Evaluate(10, 5, 4, 4).Reason);
        Assert.Equal(PearlHireBudgetRules.ReasonCycleLimitReached,
            PearlHireBudgetRules.Evaluate(10, 5, 0, 0).Reason);
    }

    [Fact]
    public void Negative_or_overplanned_inputs_are_invalid()
    {
        Assert.Equal(PearlHireBudgetRules.ReasonInvalidInput,
            PearlHireBudgetRules.Evaluate(10, -1, 4, 0).Reason);
        Assert.Equal(PearlHireBudgetRules.ReasonInvalidInput,
            PearlHireBudgetRules.Evaluate(10, 5, -1, 0).Reason);
        Assert.Equal(PearlHireBudgetRules.ReasonInvalidInput,
            PearlHireBudgetRules.Evaluate(10, 5, 4, 5).Reason);
        Assert.Equal(PearlHireBudgetRules.ReasonInvalidInput,
            PearlHireBudgetRules.Evaluate(10, 5, 4, -1).Reason);
    }

    [Fact]
    public void Defaults_match_documented_reserve_and_cycle_cap()
    {
        Assert.Equal(5, PearlHireBudgetRules.DefaultReserveCount);
        Assert.Equal(4, PearlHireBudgetRules.DefaultMaxHiresPerCycle);
    }
}
