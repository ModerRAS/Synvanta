namespace MyGardenWorld.Rules.PalaceOrders;

public sealed record PalaceInventoryReservation(long OrderId, long Quantity, long InventoryVersion);

/// <summary>
/// Pure reservation projection for palace order inventory. It identifies stock that other consumers must not use
/// at the same explicit inventory version. It performs no real atomic transaction, deduction or submission.
/// </summary>
public static class PalaceOrderInventoryReservationRules
{
    public static PalaceInventoryReservation? TryReserve(long orderId, long requiredQuantity, long inventoryQuantity, long inventoryVersion)
    {
        if (orderId <= 0 || requiredQuantity <= 0 || inventoryVersion <= 0 || inventoryQuantity < 0 || inventoryQuantity < requiredQuantity) return null;
        return new(orderId, requiredQuantity, inventoryVersion);
    }

    public static bool IsValid(PalaceInventoryReservation? reservation) =>
        reservation is not null && reservation.OrderId > 0 && reservation.Quantity > 0 && reservation.InventoryVersion > 0;

    public static bool IsIntact(PalaceInventoryReservation? reservation, long orderId, long requiredQuantity, long inventoryQuantity, long inventoryVersion)
    {
        if (!IsValid(reservation)) return false;
        if (orderId <= 0 || requiredQuantity <= 0 || inventoryQuantity < 0 || inventoryVersion <= 0) return false;
        return reservation!.OrderId == orderId && reservation.Quantity == requiredQuantity
            && reservation.InventoryVersion == inventoryVersion && inventoryQuantity >= reservation.Quantity;
    }

    public static long? AvailableForOtherUse(long inventoryQuantity, long inventoryVersion, PalaceInventoryReservation? reservation)
    {
        if (inventoryQuantity < 0 || inventoryVersion <= 0) return null;
        if (reservation is null) return inventoryQuantity;
        if (!IsValid(reservation) || reservation.InventoryVersion != inventoryVersion || inventoryQuantity < reservation.Quantity) return null;
        return inventoryQuantity - reservation.Quantity;
    }
}
