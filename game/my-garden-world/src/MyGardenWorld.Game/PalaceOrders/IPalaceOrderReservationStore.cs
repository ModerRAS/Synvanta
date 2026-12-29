using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Read-only coordinator-facing port for the palace inventory reservation file.</summary>
public interface IPalaceOrderReservationReadStore
{
    PalaceOrderReservationFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write-capable coordinator-facing port for the palace inventory reservation file.</summary>
public interface IPalaceOrderReservationStore : IPalaceOrderReservationReadStore
{
    void Write(PalaceInventoryReservation? reservation);
}
