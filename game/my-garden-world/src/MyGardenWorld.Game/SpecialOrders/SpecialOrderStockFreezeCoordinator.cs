using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

/// <summary>
/// Local coordinator for the durable special-order stock freeze. Recording goes only through the pure
/// <see cref="SpecialOrderStockFreezeRules.TryRecordShortage"/>; invalid stored state or IO failures report
/// Unavailable without writing. Evaluation is read-only and fails conservative when the stored state cannot be
/// read. It never submits an order or confirms a hand-in.
/// </summary>
public static class SpecialOrderStockFreezeCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Rejected = 1,
        Unavailable = 2,
    }

    public sealed record FreezeEvaluation(SpecialOrderStockFreezeDecision Decision, bool StoreUnavailable);

    public static CoordinatorOutcome RecordShortage(SpecialOrderStockFreezeFileStore store, SpecialOrderFingerprint? fingerprint, long missingFlowerId, long observedInventoryAtError)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == SpecialOrderStockFreezeFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(fingerprint, missingFlowerId, observedInventoryAtError);
        if (freeze is null) return CoordinatorOutcome.Rejected;
        try { store.Write(freeze); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == SpecialOrderStockFreezeFileStatus.Valid && verify.Freeze is not null
            && SpecialOrderStockFreezeRules.Matches(verify.Freeze.Fingerprint, freeze.Fingerprint)
            && verify.Freeze.MissingFlowerId == freeze.MissingFlowerId
            && verify.Freeze.ObservedInventoryAtError == freeze.ObservedInventoryAtError
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }

    public static FreezeEvaluation EvaluateFreeze(SpecialOrderStockFreezeFileStore store, SpecialOrderFingerprint? currentFingerprint, long? observedMissingInventory)
    {
        if (store is null)
            return new(new SpecialOrderStockFreezeDecision(true, "special-stock-freeze-store-unavailable-conservative"), true);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null)
            return new(new SpecialOrderStockFreezeDecision(true, "special-stock-freeze-store-unavailable-conservative"), true);
        var read = store.Read();
        if (read.Status == SpecialOrderStockFreezeFileStatus.Invalid)
            return new(new SpecialOrderStockFreezeDecision(true, "special-stock-freeze-store-unavailable-conservative"), true);
        return new(SpecialOrderStockFreezeRules.EvaluateFreeze(read.Freeze, currentFingerprint, observedMissingInventory), false);
    }
}