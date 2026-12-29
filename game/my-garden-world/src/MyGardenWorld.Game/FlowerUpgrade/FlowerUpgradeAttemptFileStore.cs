using MyGardenWorld.Rules.FlowerUpgrade;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.FlowerUpgrade;

public enum FlowerUpgradeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerUpgradeAttemptFileRead(FlowerUpgradeAttemptFileStatus Status, FlowerUpgradeAttempt? Attempt, string? Error);

/// <summary>Explicit-path atomic file storage for the flower upgrade attempt. Read and Write never
/// create, dispatch or observe attempts.</summary>
public sealed class FlowerUpgradeAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public FlowerUpgradeAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower upgrade attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public FlowerUpgradeAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(FlowerUpgradeAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(FlowerUpgradeAttemptFileStatus.Invalid, null, "flower-upgrade-attempt-file-read-failed");
                default:
                    return FlowerUpgradeAttemptCodec.TryDeserialize(text!, out var Attempt, out var error)
                        ? new(FlowerUpgradeAttemptFileStatus.Valid, Attempt, null)
                        : new(FlowerUpgradeAttemptFileStatus.Invalid, null, error ?? "flower-upgrade-attempt-file-invalid");
            }
        }
    }

    public void Write(FlowerUpgradeAttempt? attempt)
    {
        var json = FlowerUpgradeAttemptCodec.Serialize(attempt);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public FlowerUpgradeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "flower-upgrade-attempt-ledger", out error);
            return lease is null ? null : new FlowerUpgradeAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class FlowerUpgradeAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal FlowerUpgradeAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
