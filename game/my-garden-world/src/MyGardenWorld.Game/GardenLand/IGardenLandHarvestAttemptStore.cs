using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

/// <summary>Consumer-owned narrow port for the garden-land harvest coordination workflow. It exposes only
/// the storage operations the coordinator actually uses (Read, Write and exclusive-lease acquisition);
/// concrete file/memory implementations depend on this contract rather than the coordinator depending
/// on an implementation.</summary>
public interface IGardenLandHarvestAttemptStore : IGardenLandHarvestAttemptStoreRead
{
    void Write(GardenLandHarvestAttemptLedger ledger);

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}
