using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Atomic file store for the material-shop refresh attempt ledger, backed by the shared <see cref="LedgerFileStoreEngine"/>.</summary>
public sealed class MaterialShopRefreshAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MaterialShopRefreshAttemptFileStore(string path)
    {
        _path = LedgerFileStoreEngine.NormalizePath(path);
    }

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        lock (_gate)
        {
            ledger = MaterialShopRefreshAttemptLedger.Empty;
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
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
            return LedgerFileStoreEngine.TryWriteTextAtomic(_path, MaterialShopRefreshAttemptCodec.Serialize(ledger));
        }
    }

    public bool TryAcquireExclusiveLease(out MaterialShopRefreshAttemptFileLease lease)
    {
        var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "material-shop-refresh-attempt-file", out _);
        if (stream is null)
        {
            lease = null!;
            return false;
        }
        lease = new MaterialShopRefreshAttemptFileLease(stream);
        return true;
    }
}

public enum MaterialShopRefreshAttemptFileStoreReadStatus
{
    Ok,
    Missing,
    Invalid,
}

public sealed class MaterialShopRefreshAttemptFileLease : IDisposable
{
    private readonly FileStream _stream;
    private bool _disposed;

    internal MaterialShopRefreshAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
    }
}
