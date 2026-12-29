using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Read-only role for flower-art first-share storage: only the read the coordination workflow needs.
/// No write and no file path leak through this role.</summary>
public interface IFlowerArtFirstShareReader
{
    FlowerArtFirstShareFileRead Read();
}

/// <summary>Consumer-owned narrow port for the flower-art first-share coordination workflow. It exposes only
/// the storage operations the coordinator actually uses; concrete file/memory implementations depend on
/// this contract rather than the coordinator depending on an implementation.</summary>
public interface IFlowerArtFirstShareStore : IFlowerArtFirstShareReader
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(FlowerArtFirstShareLedger ledger);
}
