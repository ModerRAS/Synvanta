using MyGardenWorld.Rules.SpecialOrders;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderStockFreezeFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record SpecialOrderStockFreezeFileRead(SpecialOrderStockFreezeFileStatus Status, SpecialOrderStockFreeze? Freeze, string? Error);

/// <summary>Explicit-path atomic file storage for the special-order stock freeze. Read and Write never
/// record shortages, evaluate freezes or submit orders.</summary>
public sealed class SpecialOrderStockFreezeFileStore : ISpecialOrderStockFreezeStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public SpecialOrderStockFreezeFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit stock freeze path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public SpecialOrderStockFreezeFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(SpecialOrderStockFreezeFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(SpecialOrderStockFreezeFileStatus.Invalid, null, "special-stock-freeze-file-read-failed");
                default:
                    return SpecialOrderStockFreezeCodec.TryDeserialize(text!, out var Freeze, out var error)
                        ? new(SpecialOrderStockFreezeFileStatus.Valid, Freeze, null)
                        : new(SpecialOrderStockFreezeFileStatus.Invalid, null, error ?? "special-stock-freeze-file-invalid");
            }
        }
    }

    public void Write(SpecialOrderStockFreeze? freeze)
    {
        var json = SpecialOrderStockFreezeCodec.Serialize(freeze);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "special-stock-freeze-ledger", out errorMessage);
            return lease is null ? null : new SpecialOrderStockFreezeFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class SpecialOrderStockFreezeFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal SpecialOrderStockFreezeFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
