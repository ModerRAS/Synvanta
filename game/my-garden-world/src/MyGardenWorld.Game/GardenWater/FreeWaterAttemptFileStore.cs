using MyGardenWorld.Rules.GardenWater;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.GardenWater;

public enum FreeWaterAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FreeWaterAttemptFileRead(FreeWaterAttemptFileStatus Status, FreeWaterAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure free-water attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FreeWaterAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public FreeWaterAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit free-water attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public FreeWaterAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(FreeWaterAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(FreeWaterAttemptFileStatus.Invalid, null, "free-water-attempt-file-read-failed");
                default:
                    return FreeWaterAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(FreeWaterAttemptFileStatus.Valid, Ledger, null)
                        : new(FreeWaterAttemptFileStatus.Invalid, null, error ?? "free-water-attempt-file-read-failed");
            }
        }
    }

    public bool Write(FreeWaterAttemptLedger? ledger)
    {
        if (ledger is null) return false;
        var json = FreeWaterAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            return _storage.TryWriteTextAtomic(_path, json);
        }
    }

    public FreeWaterAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "free-water-attempt-file", out error);
            return lease is null ? null : new FreeWaterAttemptFileLease(lease);
        }
    }
}

public sealed class FreeWaterAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal FreeWaterAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
