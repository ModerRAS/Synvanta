using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>
/// Local coordinator for the durable palace inventory reservation. Recording goes only through the pure
/// <see cref="PalaceOrderInventoryReservationRules.TryReserve"/>; invalid stored state or IO failures report
/// Unavailable without writing. Evaluation is read-only and re-validates the stored reservation against the
/// fresh inventory version via the pure rules; a reservation never survives a version change.
/// It never deducts inventory or submits an order.
/// </summary>
public static class PalaceOrderReservationCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Rejected = 1,
        Unavailable = 2,
    }

    public sealed record ReservationEvaluation(bool Intact, long? AvailableForOtherUse, bool StoreUnavailable);

    public static CoordinatorOutcome Reserve(PalaceOrderReservationFileStore store, long orderId, long requiredQuantity, long inventoryQuantity, long inventoryVersion)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == PalaceOrderReservationFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var reservation = PalaceOrderInventoryReservationRules.TryReserve(orderId, requiredQuantity, inventoryQuantity, inventoryVersion);
        if (reservation is null) return CoordinatorOutcome.Rejected;
        try { store.Write(reservation); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == PalaceOrderReservationFileStatus.Valid && verify.Reservation is not null && verify.Reservation.Equals(reservation)
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }

    public static ReservationEvaluation Evaluate(PalaceOrderReservationFileStore store, long orderId, long requiredQuantity, long inventoryQuantity, long inventoryVersion)
    {
        if (store is null) return new(false, null, true);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return new(false, null, true);
        var read = store.Read();
        if (read.Status == PalaceOrderReservationFileStatus.Invalid) return new(false, null, true);
        var intact = PalaceOrderInventoryReservationRules.IsIntact(read.Reservation, orderId, requiredQuantity, inventoryQuantity, inventoryVersion);
        var available = PalaceOrderInventoryReservationRules.AvailableForOtherUse(inventoryQuantity, inventoryVersion, read.Reservation);
        return new(intact, available, false);
    }
}