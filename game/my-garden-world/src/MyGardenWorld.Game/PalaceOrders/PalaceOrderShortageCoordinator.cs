using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>
/// Local coordinator for the durable palace order shortage record. Recording goes only through the pure
/// <see cref="PalaceOrderShortageRecoveryRules.TryRecordShortage"/>; invalid stored state or IO failures report
/// Unavailable without writing. Evaluation is read-only and fails closed when the stored state cannot be read.
/// It never submits an order or retries.
/// </summary>
public static class PalaceOrderShortageCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Rejected = 1,
        Unavailable = 2,
    }

    public sealed record ShortageEvaluation(PalaceOrderShortageReevaluationDecision Decision, bool StoreUnavailable);

    public static CoordinatorOutcome RecordShortage(PalaceOrderShortageFileStore store, long orderId, long inventoryAtShortage)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == PalaceOrderShortageFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var record = PalaceOrderShortageRecoveryRules.TryRecordShortage(orderId, inventoryAtShortage);
        if (record is null) return CoordinatorOutcome.Rejected;
        try { store.Write(record); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == PalaceOrderShortageFileStatus.Valid && verify.Record is not null && verify.Record.Equals(record)
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }

    public static ShortageEvaluation Evaluate(PalaceOrderShortageFileStore store, PalaceOrderRecoveryObservation? observation)
    {
        if (store is null)
            return new(new PalaceOrderShortageReevaluationDecision(false, "palace-shortage-store-unavailable-conservative"), true);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null)
            return new(new PalaceOrderShortageReevaluationDecision(false, "palace-shortage-store-unavailable-conservative"), true);
        var read = store.Read();
        if (read.Status == PalaceOrderShortageFileStatus.Invalid)
            return new(new PalaceOrderShortageReevaluationDecision(false, "palace-shortage-store-unavailable-conservative"), true);
        return new(PalaceOrderShortageRecoveryRules.Evaluate(read.Record, observation), false);
    }
}