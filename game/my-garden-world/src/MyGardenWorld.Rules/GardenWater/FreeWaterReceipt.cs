using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Stateless evidence after a ready free-water preflight. An ok acknowledgement is never an input here.</summary>
public sealed record FreeWaterReceiptReport(
    bool Confirmed,
    string? Reason,
    bool ServerBalanceIncreaseObserved,
    bool ReceivedIndexObserved,
    long? AfterServerBalance);

public static class FreeWaterReceiptVerifier
{
    public const string ReasonBalanceIncrease = "free-water-receipt-balance-increase";
    public const string ReasonReceivedIndex = "free-water-receipt-index-observed";
    public const string ReasonBoth = "free-water-receipt-balance-and-index";
    public const string ReasonMissing = "free-water-receipt-evidence-not-observed";
    public const string ReasonInvalidBaseline = "free-water-receipt-invalid-baseline";

    public static FreeWaterReceiptReport Verify(
        FreeWaterEligibilityReport baseline,
        long beforeServerBalance,
        JsonNode? afterSyncValue,
        WaterAuthorityState? afterAuthority,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (baseline.PlannedRequest is not { } request || baseline.ActiveSlotIndex != request.Idx
            || beforeServerBalance < 0 || baseline.Phase != FreeWaterEligibilityPlanner.PhaseReady)
            return new(false, ReasonInvalidBaseline, false, false, null);
        var afterServer = afterAuthority is { Kind: WaterAuthorityKind.ServerAuthoritative, Count: { } count } && count >= 0
            ? (long?)count : null;
        var balanceIncreased = afterServer is { } after && after > beforeServerBalance;
        var indexObserved = false;
        if (FreeWaterEligibilityPlanner.TryLedger(afterSyncValue, out var ledger, out _) && ledger is not null
            && TryToday(nowUnixMs, timeZone, out var today)
            && FreeWaterEligibilityPlanner.TryReceivedIndices(ledger, today, timeZone, out var indices, out _))
            indexObserved = indices.Contains(request.Idx);
        if (!balanceIncreased && !indexObserved)
            return new(false, ReasonMissing, false, false, afterServer);
        var reason = balanceIncreased && indexObserved ? ReasonBoth : balanceIncreased ? ReasonBalanceIncrease : ReasonReceivedIndex;
        return new(true, reason, balanceIncreased, indexObserved, afterServer);
    }

    private static bool TryToday(long nowUnixMs, TimeZoneInfo timeZone, out DateOnly today)
    {
        today = default;
        if (nowUnixMs <= 0) return false;
        try
        {
            today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).DateTime);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException) { return false; }
    }
}
