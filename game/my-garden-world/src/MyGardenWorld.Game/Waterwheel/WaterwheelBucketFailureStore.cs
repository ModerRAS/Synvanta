using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Waterwheel;

public enum WaterwheelBucketFailureFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketFailureFileRead(WaterwheelBucketFailureFileStatus Status, ImmutableArray<WaterwheelBucketFailureState> Entries, string? Error);

/// <summary>Explicit-path atomic file storage for waterwheel bucket failure states. Read and Write never
/// record failures, evaluate backoff or dispatch receives.</summary>
public sealed class WaterwheelBucketFailureStore : IWaterwheelBucketFailureStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public WaterwheelBucketFailureStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit waterwheel failure path is required.", nameof(path));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketFailureFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(WaterwheelBucketFailureFileStatus.Missing, ImmutableArray<WaterwheelBucketFailureState>.Empty, null);
                case LedgerFileReadKind.Invalid:
                    return new(WaterwheelBucketFailureFileStatus.Invalid, default, "waterwheel-failure-file-read-failed");
                default:
                    return WaterwheelBucketFailureCodec.TryDeserialize(text!, out var entries, out var error)
                        ? new(WaterwheelBucketFailureFileStatus.Valid, entries, null)
                        : new(WaterwheelBucketFailureFileStatus.Invalid, default, error ?? "waterwheel-failure-file-invalid");
            }
        }
    }

    public void Write(ImmutableArray<WaterwheelBucketFailureState> entries)
    {
        if (entries.IsDefault) throw new ArgumentException("Entries array must be initialized.", nameof(entries));
        var json = WaterwheelBucketFailureCodec.Serialize(entries);
        lock (_gate)
        {
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "waterwheel-failure-ledger", out errorMessage);
            return lease is null ? null : new WaterwheelBucketFailureFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WaterwheelBucketFailureFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal WaterwheelBucketFailureFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
