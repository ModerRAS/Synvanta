using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>
/// File-backed per-month archive shard for the material-shop refresh attempt ledger. It stores the
/// exact same JSON v1 ledger format as the live file store and delegates every operation to an
/// inner live-format store so read, write and lease semantics stay identical. It never sends a
/// request or advances a phase on its own.
/// </summary>
public sealed class MaterialShopRefreshAttemptArchiveFileStore : IMaterialShopRefreshAttemptStore
{
    private readonly MaterialShopRefreshAttemptFileStore _inner;

    public MaterialShopRefreshAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new MaterialShopRefreshAttemptFileStore(path, storage);

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger) => _inner.TryRead(out ledger);

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger) => _inner.TryWrite(ledger);

    public bool TryAcquireExclusiveLease(out ILedgerLease lease) => _inner.TryAcquireExclusiveLease(out lease);
}