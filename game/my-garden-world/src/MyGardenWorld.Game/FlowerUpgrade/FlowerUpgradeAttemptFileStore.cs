using MyGardenWorld.Rules.FlowerUpgrade;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.FlowerUpgrade;

public enum FlowerUpgradeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerUpgradeAttemptFileRead(FlowerUpgradeAttemptFileStatus Status, FlowerUpgradeAttempt? Attempt, string? Error);

/// <summary>Explicit-path atomic file storage for the flower upgrade attempt. Read and Write never
/// create, dispatch or observe attempts.</summary>
public sealed class FlowerUpgradeAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerUpgradeAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower upgrade attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerUpgradeAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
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
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public FlowerUpgradeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "flower-upgrade-attempt-ledger", out error);
            return stream is null ? null : new FlowerUpgradeAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class FlowerUpgradeAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal FlowerUpgradeAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
