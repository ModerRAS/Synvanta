using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>Consumer-owned narrow port for the free-water coordination workflow. It exposes only the
/// storage operations the coordinator actually uses (Read, Write and exclusive-lease acquisition);
/// concrete file/memory implementations depend on this contract rather than the coordinator depending
/// on an implementation. Write keeps the concrete store's bool contract: false means the write did
/// not happen (null ledger, directory target or storage failure).</summary>
public interface IFreeWaterAttemptStore : IFreeWaterAttemptStoreRead
{
    bool Write(FreeWaterAttemptLedger? ledger);

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}
