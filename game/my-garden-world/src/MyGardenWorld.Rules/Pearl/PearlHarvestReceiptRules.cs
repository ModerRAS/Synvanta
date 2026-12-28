namespace MyGardenWorld.Rules.Pearl;

public enum PearlHarvestReceiptVerdict
{
    Confirmed = 0,
    Indeterminate = 1,
    Failed = 2,
}

public sealed record PearlHarvestReceiptEvaluation(PearlHarvestReceiptVerdict Verdict, string Reason);

/// <summary>
/// Pure harvest receipt evaluation (PL-02). Confirms only when the server overview after dispatch reports
/// a strictly smaller non-negative canRecvNum than before. Any other shape is not confirmation: unchanged,
/// increased, or unknown values stay Indeterminate; a dispatch that never had anything to harvest is Failed.
/// The harvest count is bookkeeping only and never proves arrival by itself.
/// </summary>
public static class PearlHarvestReceiptRules
{
    public const string ReasonConfirmed = "pearl-harvest-receipt-confirmed";
    public const string ReasonIndeterminate = "pearl-harvest-receipt-indeterminate";
    public const string ReasonFailed = "pearl-harvest-receipt-failed";

    public static PearlHarvestReceiptEvaluation Evaluate(int? beforeCanRecvNum, int? afterCanRecvNum)
    {
        if (beforeCanRecvNum is null || afterCanRecvNum is null)
            return new(PearlHarvestReceiptVerdict.Indeterminate, ReasonIndeterminate);
        if (beforeCanRecvNum.Value <= 0)
            return new(PearlHarvestReceiptVerdict.Failed, ReasonFailed);
        if (afterCanRecvNum.Value < 0 || afterCanRecvNum.Value >= beforeCanRecvNum.Value)
            return new(PearlHarvestReceiptVerdict.Indeterminate, ReasonIndeterminate);
        return new(PearlHarvestReceiptVerdict.Confirmed, ReasonConfirmed);
    }
}