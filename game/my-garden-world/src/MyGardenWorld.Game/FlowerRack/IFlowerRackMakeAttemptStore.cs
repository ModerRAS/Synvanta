using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Consumer-owned narrow port for the flower-rack make coordination workflow. It exposes only the
/// storage operations the coordinator actually uses; concrete file/memory implementations depend on this
/// contract rather than the coordinator depending on an implementation.</summary>
public interface IFlowerRackMakeAttemptStore
{
    FlowerRackMakeAttemptFileRead Read();

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(FlowerRackMakeAttemptLedger ledger);
}