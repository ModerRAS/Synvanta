using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Pearl;

/// <summary>
/// Ledger-only receipt evidence for a previously ready daily-free preflight. It is stateless and never sends,
/// persists, retries, or evaluates a reward/bag delta.
/// </summary>
public sealed record PearlDailyFreeReceiptReport(
    bool Confirmed,
    string Reason,
    long? AfterRecvDailyDateUnixMs,
    string? AfterLocalDay,
    bool RewardEvidenceEvaluated);

public static class PearlDailyFreeReceiptVerifier
{
    public const string ReasonConfirmed = "receipt-confirmed-ledger-day-advanced";
    public const string ReasonInvalidBaseline = "receipt-invalid-baseline";
    public const string ReasonLedgerUnavailable = "receipt-pending-ledger-unavailable";
    public const string ReasonDateUnknown = "receipt-pending-ledger-date-unknown";
    public const string ReasonNotAdvanced = "receipt-pending-ledger-date-not-advanced";
    public const string ReasonUnexpectedDay = "receipt-pending-ledger-day-not-expected";

    /// <summary>
    /// Confirms only when the after ledger has a valid explicit date, that date is later than the baseline
    /// ledger date, and its local day equals the dispatch-day recorded by the ready baseline.
    /// </summary>
    public static PearlDailyFreeReceiptReport Verify(
        PearlDailyFreePlan baseline,
        JsonNode? afterSyncValue,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (baseline.Phase != PearlDailyFreePlanner.PhaseReady
            || baseline.PlannedRequest is null
            || baseline.RecvDailyDateUnixMs is not { } previousMs
            || baseline.NowLocalDay is null
            || !DateOnly.TryParseExact(baseline.NowLocalDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var expectedDay))
        {
            return NotConfirmed(ReasonInvalidBaseline);
        }

        if (afterSyncValue is not JsonObject root
            || root["pearlTot"] is not JsonObject total
            || total["pearl"] is not JsonObject ledger)
        {
            return NotConfirmed(ReasonLedgerUnavailable);
        }

        if (!ledger.TryGetPropertyValue("recvDailyDate", out var dateNode)
            || !PearlDailyFreePlanner.TryParseExplicitDate(dateNode, out var afterMs)
            || !PearlDailyFreePlanner.TryLocalDay(afterMs, timeZone, out var afterDay))
        {
            return NotConfirmed(ReasonDateUnknown);
        }

        var afterDayText = afterDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (afterDay != expectedDay)
        {
            return new PearlDailyFreeReceiptReport(false, ReasonUnexpectedDay, afterMs, afterDayText, false);
        }

        if (afterMs <= previousMs)
        {
            return new PearlDailyFreeReceiptReport(false, ReasonNotAdvanced, afterMs, afterDayText, false);
        }

        return new PearlDailyFreeReceiptReport(true, ReasonConfirmed, afterMs, afterDayText, false);
    }

    private static PearlDailyFreeReceiptReport NotConfirmed(string reason) =>
        new(false, reason, null, null, false);
}
