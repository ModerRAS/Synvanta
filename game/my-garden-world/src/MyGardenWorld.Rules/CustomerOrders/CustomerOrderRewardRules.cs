namespace MyGardenWorld.Rules.CustomerOrders;

public sealed record CustomerOrderPricePair(long ItemId, long BasePrice);

public sealed record CustomerOrderRewardResult(bool Known, string Reason, long OrderQuantity, long RewardAmount);

/// <summary>
/// Pure spread-flower currency arithmetic for one order. Only a single itemId=1002 base-price pair is evidence.
/// It does not read configuration, decide order acceptance, reject orders, or dispatch anything.
/// </summary>
public static class CustomerOrderRewardRules
{
    public const long CurrencyItemId = 1002;

    public static CustomerOrderRewardResult Evaluate(long orderQuantity, IReadOnlyList<CustomerOrderPricePair>? pricePairs)
    {
        if (orderQuantity <= 0) return Unknown("customer-order-reward-quantity-invalid", orderQuantity);
        if (pricePairs is null) return Unknown("customer-order-reward-price-pairs-unknown", orderQuantity);
        CustomerOrderPricePair? match = null;
        foreach (var pair in pricePairs)
        {
            if (pair is null) return Unknown("customer-order-reward-price-pair-invalid", orderQuantity);
            if (pair.ItemId != CurrencyItemId) continue;
            if (match is not null) return Unknown("customer-order-reward-price-duplicate", orderQuantity);
            match = pair;
        }
        if (match is null) return Unknown("customer-order-reward-price-missing", orderQuantity);
        if (match.BasePrice <= 0) return Unknown("customer-order-reward-base-price-invalid", orderQuantity);
        try
        {
            var amount = checked(match.BasePrice * orderQuantity);
            return new(true, "customer-order-reward-known", orderQuantity, amount);
        }
        catch (OverflowException) { return Unknown("customer-order-reward-amount-overflow", orderQuantity); }
    }

    private static CustomerOrderRewardResult Unknown(string reason, long quantity) => new(false, reason, quantity, 0);
}
