using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Consumer-owned narrow port for the benefit-box draw attempt coordination workflow. It exposes
/// only the storage operations the coordinator actually uses; concrete file/memory implementations depend
/// on this contract rather than the coordinator depending on an implementation. Write preserves the
/// original file store's bool result and nullable-ledger semantics.
/// <para>The lease is per store only: each store locks its own file path, and there is no
/// single lease token spanning several stores. A workflow that must read or write the
/// live ledger and archive shards together (archive, <c>ReserveNext</c>) must therefore
/// acquire each store's lease itself, live first and then shards in ascending month-key
/// order, and hold all of them for the whole read/write calculation; a failed
/// acquisition reports unavailable and the caller retries instead of proceeding
/// unleased.</para></summary>
public interface IBenefitBoxDrawAttemptStore
{
    BenefitBoxDrawAttemptFileRead Read();

    /// <summary>Acquires this store's exclusive lease only; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    bool Write(BenefitBoxDrawAttemptLedger? ledger);
}
