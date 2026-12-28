namespace MyGardenWorld.Rules.FlowerRack;

public sealed record FlowerRackGoldSnapshot(int? MatureGoldCount);

public sealed record FlowerRackGoldCollectPlan(bool CanCollect, string Reason, int? PlannedCollectCount);

/// <summary>
/// Pure default-off mature-gold collect gate (R-10). Only server-reported mature gold counts;
/// missing, unknown or non-positive counts plan nothing. The planned count is bookkeeping only.
/// </summary>
public static class FlowerRackGoldCollectRules
{
    public const string ReasonDisabled = "flower-rack-collect-disabled";
    public const string ReasonSnapshotMissing = "flower-rack-collect-snapshot-missing";
    public const string ReasonMatureUnknown = "flower-rack-mature-gold-unknown";
    public const string ReasonNoneMature = "flower-rack-no-mature-gold";
    public const string ReasonOnePlan = "flower-rack-collect-one-plan";

    public static FlowerRackGoldCollectPlan Plan(FlowerRackGoldSnapshot? snapshot, bool enabled)
    {
        if (!enabled) return new(false, ReasonDisabled, null);
        if (snapshot is null) return new(false, ReasonSnapshotMissing, null);
        if (snapshot.MatureGoldCount is null) return new(false, ReasonMatureUnknown, null);
        if (snapshot.MatureGoldCount.Value <= 0) return new(false, ReasonNoneMature, null);
        return new(true, ReasonOnePlan, snapshot.MatureGoldCount);
    }
}

public enum FlowerRackGoldReceiptVerdict
{
    Confirmed = 0,
    Indeterminate = 1,
    Failed = 2,
}

public sealed record FlowerRackGoldReceipt(FlowerRackGoldReceiptVerdict Verdict, string Reason);

/// <summary>
/// Pure receipt evaluation for a gold collect (R-11). Confirmation needs both an authoritative
/// gold-currency increase and a decrease in mature gold; a successful response alone is not
/// arrival. Anything partial, unknown or reversed stays indeterminate; no retry is implied.
/// </summary>
public static class FlowerRackGoldReceiptRules
{
    public const string ReasonConfirmed = "flower-rack-gold-confirmed";
    public const string ReasonIndeterminate = "flower-rack-gold-indeterminate";
    public const string ReasonFailed = "flower-rack-gold-failed";

    public static FlowerRackGoldReceipt Evaluate(long? goldBefore, long? goldAfter, int? matureBefore, int? matureAfter)
    {
        if (goldBefore is null || goldAfter is null || matureBefore is null || matureAfter is null)
            return new(FlowerRackGoldReceiptVerdict.Indeterminate, ReasonIndeterminate);
        if (goldBefore.Value < 0 || goldAfter.Value < 0 || matureBefore.Value < 0 || matureAfter.Value < 0)
            return new(FlowerRackGoldReceiptVerdict.Indeterminate, ReasonIndeterminate);
        if (matureBefore.Value == 0) return new(FlowerRackGoldReceiptVerdict.Failed, ReasonFailed);
        if (goldAfter.Value <= goldBefore.Value || matureAfter.Value >= matureBefore.Value || matureAfter.Value < 0)
            return new(FlowerRackGoldReceiptVerdict.Indeterminate, ReasonIndeterminate);
        return new(FlowerRackGoldReceiptVerdict.Confirmed, ReasonConfirmed);
    }
}
