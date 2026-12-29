using MyGardenWorld.Rules.GardenWater;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.GardenWater;

public enum WaterwheelBucketAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketAttemptFileRead(WaterwheelBucketAttemptFileStatus Status, WaterwheelBucketAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure waterwheel bucket attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class WaterwheelBucketAttemptFileStore : IWaterwheelBucketAttemptStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public WaterwheelBucketAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit waterwheel bucket attempt path is required.", nameof(path));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(WaterwheelBucketAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(WaterwheelBucketAttemptFileStatus.Invalid, null, "waterwheel-bucket-attempt-file-read-failed");
                default:
                    return WaterwheelBucketAttemptCodec.TryDeserialize(text!, out var ledger, out var error)
                        ? new(WaterwheelBucketAttemptFileStatus.Valid, ledger, null)
                        : new(WaterwheelBucketAttemptFileStatus.Invalid, null, error ?? "waterwheel-bucket-attempt-file-invalid");
            }
        }
    }

    public void Write(WaterwheelBucketAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = WaterwheelBucketAttemptCodec.Serialize(ledger);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "waterwheel-bucket-attempt-file", out errorMessage);
            return lease is null ? null : new WaterwheelBucketAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class WaterwheelBucketAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal WaterwheelBucketAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
