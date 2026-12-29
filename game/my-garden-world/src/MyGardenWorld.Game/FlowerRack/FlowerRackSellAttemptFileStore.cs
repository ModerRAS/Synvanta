using MyGardenWorld.Rules.FlowerRack;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.FlowerRack;

public enum FlowerRackSellAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerRackSellAttemptFileRead(FlowerRackSellAttemptFileStatus Status, FlowerRackSellAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure flower-rack sell attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FlowerRackSellAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public FlowerRackSellAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-rack sell attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public FlowerRackSellAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(FlowerRackSellAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(FlowerRackSellAttemptFileStatus.Invalid, null, "flower-rack-sell-attempt-file-read-failed");
                default:
                    return FlowerRackSellAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(FlowerRackSellAttemptFileStatus.Valid, Ledger, null)
                        : new(FlowerRackSellAttemptFileStatus.Invalid, null, error ?? "flower-rack-sell-attempt-file-invalid");
            }
        }
    }

    public void Write(FlowerRackSellAttemptLedger ledger)
    {
        var json = FlowerRackSellAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public FlowerRackSellAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "flower-rack-sell-attempt-file", out error);
            return lease is null ? null : new FlowerRackSellAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class FlowerRackSellAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal FlowerRackSellAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
