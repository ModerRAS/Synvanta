using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Atomic file store for the material-shop refresh attempt ledger, backed by the shared <see cref="IAtomicLedgerStorage"/>.</summary>
public sealed class MaterialShopRefreshAttemptFileStore : IMaterialShopRefreshAttemptStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public MaterialShopRefreshAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        lock (_gate)
        {
            ledger = MaterialShopRefreshAttemptLedger.Empty;
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return MaterialShopRefreshAttemptFileStoreReadStatus.Missing;
                case LedgerFileReadKind.Invalid: return MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
                default:
                    return MaterialShopRefreshAttemptCodec.TryDeserialize(text!, out ledger)
                        ? MaterialShopRefreshAttemptFileStoreReadStatus.Ok
                        : MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
            }
        }
    }

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger)
    {
        lock (_gate)
        {
            return _storage.TryWriteTextAtomic(_path, MaterialShopRefreshAttemptCodec.Serialize(ledger));
        }
    }

    public bool TryAcquireExclusiveLease(out ILedgerLease lease)
    {
        var acquired = _storage.TryAcquireExclusiveLock(_path, "material-shop-refresh-attempt-file", out _);
        if (acquired is null)
        {
            lease = null!;
            return false;
        }
        lease = new MaterialShopRefreshAttemptFileLease(acquired);
        return true;
    }
}

public enum MaterialShopRefreshAttemptFileStoreReadStatus
{
    Ok,
    Missing,
    Invalid,
}

public sealed class MaterialShopRefreshAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;

    internal MaterialShopRefreshAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
