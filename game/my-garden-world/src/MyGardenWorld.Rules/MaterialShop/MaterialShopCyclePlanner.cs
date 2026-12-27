namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Explicit read-only switches; no account setting or environment is loaded by this rule.</summary>
public sealed record MaterialShopCyclePolicy(
    bool Enabled,
    bool PurchasesEnabled,
    bool RefreshEnabled,
    int? MaxYuanbaoCost,
    string? WindowStart = null,
    string? WindowEnd = null);

/// <summary>
/// Composite pure snapshot preflight tying static config, board, balances, timezone window, purchase quote,
/// and refresh quote together. It only returns evidence and candidates, never sends enter/buy/refresh.
/// </summary>
public sealed record MaterialShopCycleReport(
    bool PreflightOnly,
    bool WritesSupported,
    string Phase,
    IReadOnlyList<string> Reasons,
    MaterialShopStaticConfig Config,
    MaterialShopBoardReport? Board,
    MaterialShopResourceBalances? Balances,
    MaterialShopRefreshWindowReport? Window,
    MaterialShopPurchasePlanReport? Purchases,
    MaterialShopRefreshQuote? Refresh);

public static class MaterialShopCyclePlanner
{
    public const string PhaseBlocked = "cycle-blocked";
    public const string PhaseReady = "cycle-preflight-ready";
    public const string PhaseIdle = "cycle-idle";

    public static MaterialShopCycleReport Preflight(
        System.Text.Json.Nodes.JsonNode? syncValue,
        MaterialShopStaticConfig config,
        MaterialShopCyclePolicy? policy,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (policy is null || !policy.Enabled)
            return Blocked(config, "material-shop-disabled");
        if (!config.Available)
            return Blocked(config, "material-shop-config-unavailable");
        var board = MaterialShopBoardReader.Read(syncValue, config);
        var balances = MaterialShopResourceReader.Read(syncValue);
        var window = MaterialShopRefreshWindowRules.Evaluate(nowUnixMs, timeZone, policy.WindowStart, policy.WindowEnd);
        var purchases = policy.PurchasesEnabled
            ? MaterialShopPurchasePlanner.Plan(board.LedgerKnown ? board.Rows : null, balances.GoldKnown ? balances.Gold : null, true)
            : MaterialShopPurchasePlanner.Plan([], null, false);
        MaterialShopRefreshQuote? refresh;
        if (!policy.RefreshEnabled)
            refresh = MaterialShopRefreshQuotePlanner.Quote(false, false, false, 0, null, policy.MaxYuanbaoCost, null);
        else if (!window.WindowValid)
            refresh = new MaterialShopRefreshQuote(MaterialShopRefreshQuotePlanner.PhaseBlocked, window.Reason,
                board.MrCount ?? -1, null, null, null, MaterialShopRefreshRules.NormalizeMaxYuanbaoCost(policy.MaxYuanbaoCost));
        else
            refresh = MaterialShopRefreshQuotePlanner.Quote(true, window.IsOpen, board.LedgerKnown,
                board.MrCount ?? -1, config.FreeRefreshTimes, policy.MaxYuanbaoCost,
                balances.YuanbaoKnown ? balances.Yuanbao : null);
        var reasons = new List<string>();
        if (board.Error is not null) reasons.Add(board.Error);
        if (board.Issues.Count > 0 && board.Rows.Count == 0) reasons.AddRange(board.Issues);
        if (policy.PurchasesEnabled && purchases.Phase == MaterialShopPurchasePlanner.PhaseBlocked && purchases.Reason is not null)
            reasons.Add(purchases.Reason);
        if (policy.RefreshEnabled && refresh.Phase == MaterialShopRefreshQuotePlanner.PhaseBlocked)
            reasons.Add(refresh.Reason);
        var hasCandidate = policy.PurchasesEnabled && purchases.PlannedRows.Count > 0
            || policy.RefreshEnabled && refresh.Phase == MaterialShopRefreshQuotePlanner.PhaseEligible;
        var phase = hasCandidate ? PhaseReady : board.LedgerKnown ? PhaseIdle : PhaseBlocked;
        return new(true, false, phase, reasons.Distinct().ToArray(), config, board, balances, window, purchases, refresh);
    }

    private static MaterialShopCycleReport Blocked(MaterialShopStaticConfig config, string reason) =>
        new(true, false, PhaseBlocked, [reason], config, null, null, null, null, null);
}
