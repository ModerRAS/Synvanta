namespace MyGardenWorld.Rules.Pearl;

/// <summary>

/// Pure receipt evaluation for one planned pearl hire. It confirms only when the authoritative
/// after-state proves this planned hire: either the reported <c>laborUid</c> equals the planned
/// destination UID, or the authoritative hire-item ledger dropped by exactly one and the hire
/// entered (a positive labor end time). Any other evidence is pending, a mismatch, a server
/// shortage, or an invalid baseline; every non-confirmed outcome stops the round (PL-10).
/// It never sends, persists, deducts locally, or retries (PL-12).
/// </summary>
public sealed record PearlHireReceiptReport(
    bool Confirmed,
    string Reason,
    long? PlannedUid,
    long? AfterLaborUid,
    long? AfterLaborEndUnixSeconds,
    int? HireItemCountBefore,
    int? HireItemCountAfter,
    bool ShouldStopRound);

public static class PearlHireReceiptRules
{
    public const string ReasonInvalidBaseline = "pearl-hire-receipt-invalid-baseline";
    public const string ReasonConfirmedLaborUid = "pearl-hire-receipt-confirmed-labor-uid";
    public const string ReasonConfirmedLedger = "pearl-hire-receipt-confirmed-ledger-deduction";
    public const string ReasonShortage = "pearl-hire-receipt-server-shortage";
    public const string ReasonLaborUidMismatch = "pearl-hire-receipt-labor-uid-mismatch";
    public const string ReasonPendingLaborState = "pearl-hire-receipt-pending-labor-state";
    public const string ReasonPendingCountUnknown = "pearl-hire-receipt-pending-count-unknown";
    public const string ReasonPendingNoDeduction = "pearl-hire-receipt-pending-no-deduction";

    public static PearlHireReceiptReport Evaluate(
        long? plannedUid,
        int? hireItemCountBefore,
        int? hireItemCountAfter,
        long? afterLaborUid,
        long? afterLaborEndUnixSeconds,
        bool serverReportedShortage)
    {
        if (plannedUid is not { } planned || planned <= 0
            || hireItemCountBefore is < 0
            || hireItemCountAfter is < 0
            || afterLaborUid is < 0
            || afterLaborEndUnixSeconds is < 0)
        {
            return new(false, ReasonInvalidBaseline, plannedUid, afterLaborUid,
                afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, true);
        }

        if (serverReportedShortage)
        {
            return new(false, ReasonShortage, planned, afterLaborUid,
                afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, true);
        }

        if (afterLaborUid is { } laborUid)
        {
            if (laborUid != planned)
            {
                return new(false, ReasonLaborUidMismatch, planned, laborUid,
                    afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, true);
            }

            if (afterLaborEndUnixSeconds is > 0)
            {
                return new(true, ReasonConfirmedLaborUid, planned, laborUid,
                    afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, false);
            }

            return new(false, ReasonPendingLaborState, planned, laborUid,
                afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, true);
        }

        if (hireItemCountBefore is not { } before || hireItemCountAfter is not { } after)
        {
            return new(false, ReasonPendingCountUnknown, planned, null,
                afterLaborEndUnixSeconds, hireItemCountBefore, hireItemCountAfter, true);
        }

        if (after == before - 1 && afterLaborEndUnixSeconds is > 0)
        {
            return new(true, ReasonConfirmedLedger, planned, null,
                afterLaborEndUnixSeconds, before, after, false);
        }

        return new(false, ReasonPendingNoDeduction, planned, null,
            afterLaborEndUnixSeconds, before, after, true);
    }
}
