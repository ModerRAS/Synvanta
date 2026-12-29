using MyGardenWorld.Rules.FlowerRack;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.FlowerRack;

public enum FlowerRackMakeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerRackMakeAttemptFileRead(FlowerRackMakeAttemptFileStatus Status, FlowerRackMakeAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure flower-rack make attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FlowerRackMakeAttemptFileStore : IFlowerRackMakeAttemptStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public FlowerRackMakeAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-rack make attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public FlowerRackMakeAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(FlowerRackMakeAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(FlowerRackMakeAttemptFileStatus.Invalid, null, "flower-rack-make-attempt-file-read-failed");
                default:
                    return FlowerRackMakeAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(FlowerRackMakeAttemptFileStatus.Valid, Ledger, null)
                        : new(FlowerRackMakeAttemptFileStatus.Invalid, null, error ?? "flower-rack-make-attempt-file-invalid");
            }
        }
    }

    public void Write(FlowerRackMakeAttemptLedger ledger)
    {
        var json = FlowerRackMakeAttemptCodec.Serialize(ledger);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "flower-rack-make-attempt-file", out errorMessage);
            return lease is null ? null : new FlowerRackMakeAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class FlowerRackMakeAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal FlowerRackMakeAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
