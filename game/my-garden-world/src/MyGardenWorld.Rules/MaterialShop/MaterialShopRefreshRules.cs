namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Pure material shop refresh cost/cap/quota arithmetic; no window, shop ledger, request, or payment is performed.</summary>
public static class MaterialShopRefreshRules
{
    public const int DefaultMaxYuanbaoCost = 4;
    public const int HardMaxYuanbaoCost = 16;
    public const long MaxRefreshAttemptsPerCycle = 16;

    /// <summary>Finite non-negative values floor and clamp to 16; invalid values fall back to the default 4.</summary>
    public static int NormalizeMaxYuanbaoCost(double? configured)
    {
        if (configured is not { } raw || !double.IsFinite(raw) || raw < 0) return DefaultMaxYuanbaoCost;
        return (int)Math.Min(HardMaxYuanbaoCost, Math.Floor(raw));
    }

    /// <summary>Cost of the next manual refresh after mrCount refreshes. Negative counts are invalid.</summary>
    public static bool TryNextRefreshCost(long mrCount, out int cost)
    {
        cost = 0;
        if (mrCount < 0) return false;
        cost = mrCount switch
        {
            < 3 => 0,
            <= 6 => 1 << (int)(mrCount - 3),
            7 => 12,
            8 => 16,
            _ => 20,
        };
        return true;
    }

    /// <summary>Only explicit non-negative integer static configuration creates free credits; invalid/missing is unknown.</summary>
    public static bool TryRemainingFreeRefreshes(int? configuredFreeRefreshTimes, long mrCount, out int remaining)
    {
        remaining = 0;
        if (configuredFreeRefreshTimes is not { } configured || configured < 0 || mrCount < 0) return false;
        var value = configured - mrCount;
        remaining = value <= 0 ? 0 : value > int.MaxValue ? int.MaxValue : (int)value;
        return true;
    }
}

public sealed record MaterialShopRefreshQuote(
    string Phase,
    string Reason,
    long MrCount,
    int? NextCost,
    int? RemainingFreeRefreshes,
    string? Kind,
    int EffectiveMaxYuanbaoCost);

public static class MaterialShopRefreshQuotePlanner
{
    public const string PhaseEligible = "eligible-readonly";
    public const string PhaseBlocked = "blocked";
    public const string KindFree = "free";
    public const string KindPaid = "paid";

    /// <summary>
    /// Caller supplies explicit enablement/window/mrCount/free quota/yuanbao balance. This only quotes one next
    /// refresh tier and never attempts a refresh or verifies any ledger transition.
    /// </summary>
    public static MaterialShopRefreshQuote Quote(
        bool enabled,
        bool windowOpen,
        bool shopLedgerKnown,
        long mrCount,
        int? configuredFreeRefreshTimes,
        int? configuredMaxYuanbaoCost,
        long? yuanbaoBalance)
    {
        var max = MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(configuredMaxYuanbaoCost);
        if (!enabled) return Blocked("material-shop-refresh-disabled", mrCount, max);
        if (!windowOpen) return Blocked("material-shop-refresh-outside-window", mrCount, max);
        if (!shopLedgerKnown) return Blocked("material-shop-refresh-ledger-unknown", mrCount, max);
        if (!MaterialShopRefreshRules.TryNextRefreshCost(mrCount, out var cost))
            return Blocked("material-shop-refresh-counter-invalid", mrCount, max);
        if (!MaterialShopRefreshRules.TryRemainingFreeRefreshes(configuredFreeRefreshTimes, mrCount, out var remaining))
            return Blocked("material-shop-refresh-quota-unknown", mrCount, max);
        if (remaining > 0)
            return new MaterialShopRefreshQuote(PhaseEligible, "material-shop-refresh-free", mrCount, cost, remaining, KindFree, max);
        if (cost > max)
            return Blocked("material-shop-refresh-cost-over-limit", mrCount, max, cost, remaining);
        if (yuanbaoBalance is not { } balance || balance < cost)
            return Blocked("material-shop-refresh-yuanbao-unknown-or-insufficient", mrCount, max, cost, remaining);
        return new MaterialShopRefreshQuote(PhaseEligible, "material-shop-refresh-paid-within-limit", mrCount, cost, remaining, KindPaid, max);
    }

    private static MaterialShopRefreshQuote Blocked(string reason, long mrCount, int max, int? cost = null, int? remaining = null) =>
        new(PhaseBlocked, reason, mrCount, cost, remaining, null, max);
}
