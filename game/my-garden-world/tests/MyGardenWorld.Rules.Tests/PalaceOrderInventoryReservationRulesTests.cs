using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class PalaceOrderInventoryReservationRulesTests
{
    [Fact]
    public void TryReserve_requires_positive_order_quantity_version_and_nonnegative_enough_inventory()
    {
        Assert.Equal(new PalaceInventoryReservation(801, 20, 7), PalaceOrderInventoryReservationRules.TryReserve(801, 20, 20, 7)); Assert.Equal(new PalaceInventoryReservation(1, 1, 1), PalaceOrderInventoryReservationRules.TryReserve(1, 1, 5, 1)); Assert.Equal(new PalaceInventoryReservation(801, 20, 7), PalaceOrderInventoryReservationRules.TryReserve(801, 20, long.MaxValue, 7));
        foreach (var order in new[] { 0L, -1L, long.MinValue }) Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(order, 1, 1, 1));
        foreach (var qty in new[] { 0L, -1L, long.MinValue }) Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(1, qty, 10, 1));
        foreach (var version in new[] { 0L, -1L, long.MinValue }) Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(1, 1, 10, version));
        foreach (var inventory in new[] { -1L, long.MinValue }) Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(1, 1, inventory, 1)); Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(801, 20, 19, 7)); Assert.Null(PalaceOrderInventoryReservationRules.TryReserve(801, 20, 0, 7));
    }

    [Fact]
    public void Available_for_other_use_subtracts_the_exact_reserved_quantity_only_in_same_known_inventory_version()
    {
        var reservation = new PalaceInventoryReservation(801, 20, 7); Assert.True(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, reservation) == 5); Assert.Equal(0, PalaceOrderInventoryReservationRules.AvailableForOtherUse(20, 7, reservation)); Assert.Equal(long.MaxValue - 20, PalaceOrderInventoryReservationRules.AvailableForOtherUse(long.MaxValue, 7, reservation));
        Assert.Equal(25, PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, null)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 8, reservation)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 0, reservation)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(-1, 7, reservation)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 0, null)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(-1, 7, null)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(19, 7, reservation)); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(20, 8, reservation));
        Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, reservation with { OrderId = 0 })); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, reservation with { Quantity = 0 })); Assert.Null(PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, reservation with { InventoryVersion = 0 }));
    }

    [Fact]
    public void IsIntact_requires_same_order_required_quantity_version_and_covering_stock_and_invalid_reservation_is_rejected()
    {
        var reservation = new PalaceInventoryReservation(801, 20, 7); Assert.True(PalaceOrderInventoryReservationRules.IsValid(reservation)); Assert.False(PalaceOrderInventoryReservationRules.IsValid(null)); foreach (var bad in new PalaceInventoryReservation[] { reservation with { OrderId = 0 }, reservation with { Quantity = 0 }, reservation with { InventoryVersion = 0 } }) Assert.False(PalaceOrderInventoryReservationRules.IsValid(bad));
        Assert.True(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, 20, 7)); Assert.True(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, 25, 7));
        Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 802, 20, 25, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 21, 25, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, 25, 8)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, 19, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(null, 801, 20, 25, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 0, 20, 25, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 0, 25, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, -1, 7)); Assert.False(PalaceOrderInventoryReservationRules.IsIntact(reservation, 801, 20, 25, 0));
        var input = reservation; var available = PalaceOrderInventoryReservationRules.AvailableForOtherUse(25, 7, reservation); Assert.Equal(reservation, input); Assert.Equal(5, available);
    }
}
