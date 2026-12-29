using MyGardenWorld.Rules.GardenWater;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Waterwheel;

public enum WaterwheelBucketGenerationFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketGenerationFileRead(WaterwheelBucketGenerationFileStatus Status, WaterwheelBucketGenerationState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the waterwheel bucket generation timer state. Read and
/// Write never plan generations, claim buckets or select rewards.</summary>
public sealed class WaterwheelBucketGenerationFileStore : IWaterwheelBucketGenerationStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public WaterwheelBucketGenerationFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit bucket generation path is required.", nameof(path));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketGenerationFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(WaterwheelBucketGenerationFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(WaterwheelBucketGenerationFileStatus.Invalid, null, "waterwheel-generation-file-read-failed");
                default:
                    return WaterwheelBucketGenerationCodec.TryDeserialize(text!, out var state, out var error)
                        ? new(WaterwheelBucketGenerationFileStatus.Valid, state, null)
                        : new(WaterwheelBucketGenerationFileStatus.Invalid, null, error ?? "waterwheel-generation-file-invalid");
            }
        }
    }

    public void Write(WaterwheelBucketGenerationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = WaterwheelBucketGenerationCodec.Serialize(state);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "waterwheel-generation-ledger", out errorMessage);
            return lease is null ? null : new WaterwheelBucketGenerationFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WaterwheelBucketGenerationFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal WaterwheelBucketGenerationFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
