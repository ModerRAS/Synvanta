using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Read-only role for flower-upgrade attempt storage: only the read the coordination workflow
/// needs. No write and no file path leak through this role.</summary>
public interface IFlowerUpgradeAttemptReader
{
    FlowerUpgradeAttemptFileRead Read();
}

/// <summary>Consumer-owned narrow port for the flower-upgrade attempt coordination workflow. It exposes
/// only the storage operations the coordinator actually uses; concrete file/memory implementations depend
/// on this contract rather than the coordinator depending on an implementation.</summary>
public interface IFlowerUpgradeAttemptStore : IFlowerUpgradeAttemptReader
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(FlowerUpgradeAttempt? attempt);
}
