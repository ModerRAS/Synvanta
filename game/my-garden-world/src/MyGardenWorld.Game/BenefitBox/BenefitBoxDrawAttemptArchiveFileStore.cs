using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>
/// File-backed archive for benefit-box draw attempt ledgers whose entries have been moved out of the
/// live ledger by <see cref="BenefitBoxDrawAttemptArchiveCoordinator"/>. It stores the exact same
/// JSON v1 ledger format as <see cref="BenefitBoxDrawAttemptFileStore"/> and delegates every operation
/// to an inner live-format store so read, write and lease semantics stay identical. It never sends a
/// request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class BenefitBoxDrawAttemptArchiveFileStore : IBenefitBoxDrawAttemptStore
{
    private readonly BenefitBoxDrawAttemptFileStore _inner;

    public BenefitBoxDrawAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new BenefitBoxDrawAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public BenefitBoxDrawAttemptFileRead Read() => _inner.Read();

    public bool Write(BenefitBoxDrawAttemptLedger? ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
