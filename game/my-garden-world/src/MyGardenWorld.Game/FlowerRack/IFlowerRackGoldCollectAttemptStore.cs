using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Read-only role for flower-rack gold-collect attempt storage: only the read the coordination
/// workflow needs. No write and no file path leak through this role.</summary>
public interface IFlowerRackGoldCollectAttemptReader
{
    FlowerRackGoldCollectAttemptFileRead Read();
}

/// <summary>Consumer-owned narrow port for the flower-rack gold-collect attempt coordination workflow.
/// It exposes only the storage operations the coordinator actually uses; concrete file/memory
/// implementations depend on this contract rather than the coordinator depending on an implementation.</summary>
public interface IFlowerRackGoldCollectAttemptStore : IFlowerRackGoldCollectAttemptReader
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(FlowerRackGoldCollectAttemptLedger ledger);
}
