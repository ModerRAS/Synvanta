namespace MyGardenWorld.Rules.TeamOrders;

public sealed record TeamOrderSubmitGate(bool CanSubmit, string Reason);

/// <summary>
/// Pure submit gate and run safety limits (TO-14/TO-15). Refresh-only flowers never submit;
/// unknown or insufficient stock never submits. Request cap 400, unknown-state cap 8.
/// </summary>
public static class TeamOrderSubmitGateRules
{
    public const int MaxRequests = 400;
    public const int MaxUnknownStates = 8;
    public const string ReasonDisabled = "team-order-submit-disabled";
    public const string ReasonRefreshOnly = "team-order-refresh-only-flower";
    public const string ReasonStockUnknown = "team-order-stock-unknown";
    public const string ReasonInsufficientStock = "team-order-insufficient-stock";
    public const string ReasonOk = "team-order-submit-ok";
    public const string ReasonRequestLimit = "team-order-request-limit";
    public const string ReasonUnknownLimit = "team-order-unknown-state-limit";
    public const string ReasonRunOk = "team-order-run-ok";

    private static readonly HashSet<string> RefreshOnlyFlowers = new(StringComparer.Ordinal)
    {
        "曼珠沙华",
        "伯利恒之星",
    };

    public static bool IsRefreshOnlyFlower(string? flowerName) => flowerName is not null && RefreshOnlyFlowers.Contains(flowerName);

    public static TeamOrderSubmitGate EvaluateSubmit(bool enabled, string? flowerName, long? stock, long required)
    {
        if (!enabled) return new(false, ReasonDisabled);
        if (IsRefreshOnlyFlower(flowerName)) return new(false, ReasonRefreshOnly);
        if (stock is null || required <= 0 || stock.Value < 0) return new(false, ReasonStockUnknown);
        if (stock.Value < required) return new(false, ReasonInsufficientStock);
        return new(true, ReasonOk);
    }

    public static (bool CanContinue, string Reason) EvaluateRunLimit(int requestCount, int unknownStateCount)
    {
        if (requestCount < 0 || unknownStateCount < 0) return (false, ReasonInvalidRunInput);
        if (requestCount >= MaxRequests) return (false, ReasonRequestLimit);
        if (unknownStateCount >= MaxUnknownStates) return (false, ReasonUnknownLimit);
        return (true, ReasonRunOk);
    }

    private const string ReasonInvalidRunInput = "team-order-run-input-invalid";
}