namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Pre-normalized row evidence only. No wire action fields are constructed or forwarded here.</summary>
public sealed record MaterialShopPurchaseRow(long ShopId, bool CanBuy, long? PriceItemId, long? PriceNum);

public sealed record MaterialShopSkippedRow(long? ShopId, string Reason);
public sealed record MaterialShopPurchaseCandidate(long ShopId, long PriceNum);

public sealed record MaterialShopPurchasePlanReport(
    bool PreflightOnly,
    bool WritesSupported,
    string Phase,
    string? Reason,
    IReadOnlyList<MaterialShopPurchaseCandidate> PlannedRows,
    IReadOnlyList<MaterialShopSkippedRow> SkippedRows,
    long? PlannedGoldCost,
    long? RemainingGold);

/// <summary>Default-disabled pure greedy quote. It does not construct gs.shopCultivate.buy arguments or send anything.</summary>
public sealed class MaterialShopPurchasePlanner
{
    public const long GoldItemId = 11;
    public const string PhaseBlocked = "purchase-plan-blocked";
    public const string PhaseIdle = "purchase-idle";
    public const string PhaseReady = "purchase-preflight-ready";

    public static MaterialShopPurchasePlanReport Plan(IReadOnlyList<MaterialShopPurchaseRow>? rows, long? goldBalance, bool enabled)
    {
        if (!enabled) return Blocked("material-shop-purchase-disabled");
        if (goldBalance is not { } balance || balance < 0) return Blocked("material-shop-gold-balance-unknown");
        if (rows is null) return Blocked("material-shop-rows-unknown");
        var remaining = balance;
        long cost = 0;
        var candidates = new List<MaterialShopPurchaseCandidate>();
        var skipped = new List<MaterialShopSkippedRow>();
        var seen = new HashSet<long>();
        foreach (var row in rows)
        {
            if (row is null || row.ShopId <= 0)
            {
                skipped.Add(new(null, "material-shop-row-id-invalid"));
                continue;
            }
            if (!seen.Add(row.ShopId))
            {
                skipped.Add(new(row.ShopId, "material-shop-row-duplicate"));
                continue;
            }
            if (!row.CanBuy)
            {
                skipped.Add(new(row.ShopId, "material-shop-row-can-buy-false"));
                continue;
            }
            if (row.PriceItemId != GoldItemId)
            {
                skipped.Add(new(row.ShopId, "material-shop-row-non-gold-or-currency-unknown"));
                continue;
            }
            if (row.PriceNum is not { } price || price <= 0)
            {
                skipped.Add(new(row.ShopId, "material-shop-row-price-invalid"));
                continue;
            }
            if (price > remaining)
            {
                skipped.Add(new(row.ShopId, "material-shop-row-insufficient-gold"));
                continue;
            }
            remaining -= price;
            cost += price;
            candidates.Add(new(row.ShopId, price));
        }
        return new MaterialShopPurchasePlanReport(true, false, candidates.Count > 0 ? PhaseReady : PhaseIdle,
            null, candidates, skipped, cost, remaining);
    }

    private static MaterialShopPurchasePlanReport Blocked(string reason) =>
        new(true, false, PhaseBlocked, reason, [], [], null, null);
}
