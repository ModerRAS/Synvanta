using MyGardenWorld.Rules.MaterialShop;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.MaterialShop;

public enum MaterialShopPurchaseAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MaterialShopPurchaseAttemptFileRead(MaterialShopPurchaseAttemptFileStatus Status, MaterialShopPurchaseAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure material-shop purchase attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class MaterialShopPurchaseAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public MaterialShopPurchaseAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit material-shop purchase attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public MaterialShopPurchaseAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(MaterialShopPurchaseAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(MaterialShopPurchaseAttemptFileStatus.Invalid, null, "material-shop-purchase-attempt-file-read-failed");
                default:
                    return MaterialShopPurchaseAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(MaterialShopPurchaseAttemptFileStatus.Valid, Ledger, null)
                        : new(MaterialShopPurchaseAttemptFileStatus.Invalid, null, error ?? "material-shop-purchase-attempt-file-invalid");
            }
        }
    }

    public void Write(MaterialShopPurchaseAttemptLedger ledger)
    {
        var json = MaterialShopPurchaseAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public MaterialShopPurchaseAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "material-shop-purchase-attempt-file", out error);
            return lease is null ? null : new MaterialShopPurchaseAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class MaterialShopPurchaseAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal MaterialShopPurchaseAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
