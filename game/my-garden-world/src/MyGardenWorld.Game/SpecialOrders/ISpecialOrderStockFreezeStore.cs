using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

/// <summary>Read-only coordinator-facing port for the special-order stock freeze file.</summary>
public interface ISpecialOrderStockFreezeReadStore
{
    SpecialOrderStockFreezeFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write-capable coordinator-facing port for the special-order stock freeze file.</summary>
public interface ISpecialOrderStockFreezeStore : ISpecialOrderStockFreezeReadStore
{
    void Write(SpecialOrderStockFreeze? freeze);
}
