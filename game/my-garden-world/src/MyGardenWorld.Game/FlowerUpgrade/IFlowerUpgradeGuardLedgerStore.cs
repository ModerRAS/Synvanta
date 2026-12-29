using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Read-only role for flower-upgrade guard ledger storage: only the read the coordination
/// workflow needs. No write and no file path leak through this role.</summary>
public interface IFlowerUpgradeGuardLedgerReaderStore
{
    FlowerUpgradeLedgerFileRead Read();
}

/// <summary>Consumer-owned narrow port for the flower-upgrade guard ledger coordination workflow. It
/// exposes only the storage operations the coordinator actually uses; concrete file/memory
/// implementations depend on this contract rather than the coordinator depending on an implementation.</summary>
public interface IFlowerUpgradeGuardLedgerStore : IFlowerUpgradeGuardLedgerReaderStore
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(FlowerUpgradeGuardLedgerState state);
}

/// <summary>Read-only role over the guard ledger coordinator for read-only consumers such as the file
/// state source: only the day read, no reserve/settle/write surface.</summary>
public interface IFlowerUpgradeGuardLedgerReader
{
    FlowerUpgradeLedgerOperation Read(long nowUnixMs, TimeZoneInfo timeZone);
}
