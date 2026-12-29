using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Read-only coordinator-facing port for the palace order shortage file.</summary>
public interface IPalaceOrderShortageReadStore
{
    PalaceOrderShortageFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write-capable coordinator-facing port for the palace order shortage file.</summary>
public interface IPalaceOrderShortageStore : IPalaceOrderShortageReadStore
{
    void Write(PalaceOrderShortageRecord? record);
}
