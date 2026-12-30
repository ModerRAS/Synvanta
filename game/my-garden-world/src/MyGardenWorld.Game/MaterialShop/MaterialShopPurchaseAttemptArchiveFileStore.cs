using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>
/// File-backed archive for material-shop purchase attempt ledgers moved out of the live ledger by
/// <see cref="MaterialShopPurchaseAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner live-format store so read,
/// write and lease semantics stay identical. It never sends a request, observes a receipt or advances
/// a phase on its own.
/// </summary>
public sealed class MaterialShopPurchaseAttemptArchiveFileStore : IMaterialShopPurchaseAttemptStore
{
    private readonly MaterialShopPurchaseAttemptFileStore _inner;

    public MaterialShopPurchaseAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new MaterialShopPurchaseAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public MaterialShopPurchaseAttemptFileRead Read() => _inner.Read();

    public void Write(MaterialShopPurchaseAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
