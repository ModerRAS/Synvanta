using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Consumer-owned narrow port for the benefit-box draw attempt coordination workflow. It exposes
/// only the storage operations the coordinator actually uses; concrete file/memory implementations depend
/// on this contract rather than the coordinator depending on an implementation. Write preserves the
/// original file store's bool result and nullable-ledger semantics.</summary>
public interface IBenefitBoxDrawAttemptStore
{
    BenefitBoxDrawAttemptFileRead Read();

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    bool Write(BenefitBoxDrawAttemptLedger? ledger);
}