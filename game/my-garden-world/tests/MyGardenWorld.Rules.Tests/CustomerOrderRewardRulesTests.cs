using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderRewardRulesTests
{
    [Fact]
    public void Exactly_one_currency_pair_multiplies_base_by_positive_order_quantity_and_ignores_other_items()
    {
        var result = CustomerOrderRewardRules.Evaluate(7, [new(1001, 999), new(1002, 25), new(1003, 5)]);
        Assert.True(result.Known); Assert.Equal("customer-order-reward-known", result.Reason); Assert.Equal(7, result.OrderQuantity); Assert.Equal(175, result.RewardAmount);
        var one = CustomerOrderRewardRules.Evaluate(1, [new(1002, 1)]); Assert.True(one.Known); Assert.Equal(1, one.RewardAmount);
        var large = CustomerOrderRewardRules.Evaluate(2, [new(1002, long.MaxValue / 2)]); Assert.True(large.Known); Assert.Equal(long.MaxValue - 1, large.RewardAmount);
    }

    [Fact]
    public void Missing_duplicate_or_nonpositive_pairs_and_quantities_fail_closed_without_reward()
    {
        Assert.Equal("customer-order-reward-quantity-invalid", CustomerOrderRewardRules.Evaluate(0, [new(1002, 10)]).Reason);
        Assert.Equal("customer-order-reward-quantity-invalid", CustomerOrderRewardRules.Evaluate(-1, [new(1002, 10)]).Reason);
        Assert.Equal("customer-order-reward-price-pairs-unknown", CustomerOrderRewardRules.Evaluate(1, null).Reason);
        Assert.Equal("customer-order-reward-price-pair-invalid", CustomerOrderRewardRules.Evaluate(1, [null!]).Reason);
        Assert.Equal("customer-order-reward-price-missing", CustomerOrderRewardRules.Evaluate(1, []).Reason);
        Assert.Equal("customer-order-reward-price-missing", CustomerOrderRewardRules.Evaluate(1, [new(1001, 10), new(1003, 20)]).Reason);
        Assert.Equal("customer-order-reward-price-duplicate", CustomerOrderRewardRules.Evaluate(1, [new(1002, 10), new(1002, 10)]).Reason);
        Assert.Equal("customer-order-reward-base-price-invalid", CustomerOrderRewardRules.Evaluate(1, [new(1002, 0)]).Reason);
        Assert.Equal("customer-order-reward-base-price-invalid", CustomerOrderRewardRules.Evaluate(1, [new(1002, -5)]).Reason);
        var overflow = CustomerOrderRewardRules.Evaluate(2, [new(1002, long.MaxValue)]);
        Assert.False(overflow.Known); Assert.Equal("customer-order-reward-amount-overflow", overflow.Reason); Assert.Equal(0, overflow.RewardAmount);
    }

    [Fact]
    public void Unknown_results_never_carry_a_nonzero_reward_and_no_arith_throws_for_bad_inputs()
    {
        foreach (var result in new[] { CustomerOrderRewardRules.Evaluate(0, [new(1002, 1)]), CustomerOrderRewardRules.Evaluate(1, null), CustomerOrderRewardRules.Evaluate(1, []), CustomerOrderRewardRules.Evaluate(1, [new(1002, 0)]), CustomerOrderRewardRules.Evaluate(long.MaxValue, [new(1002, long.MaxValue)]) })
        {
            Assert.False(result.Known); Assert.Equal(0, result.RewardAmount); Assert.StartsWith("customer-order-reward-", result.Reason);
        }
        Assert.Equal(1002, CustomerOrderRewardRules.CurrencyItemId);
    }
}
