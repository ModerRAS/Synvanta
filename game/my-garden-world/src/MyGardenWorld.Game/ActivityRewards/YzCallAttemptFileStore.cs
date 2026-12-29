using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

public enum YzCallAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record YzCallAttemptFileRead(YzCallAttemptFileStatus Status, YzCallAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure YzCall attempt ledger, backed by the shared
/// <see cref="IAtomicLedgerStorage"/>. Never sends a request, observes a receipt or advances a
/// phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class YzCallAttemptFileStore : IYzCallAttemptStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public YzCallAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public YzCallAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(YzCallAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(YzCallAttemptFileStatus.Invalid, null, "yzcall-attempt-file-read-failed");
                default:
                    return YzCallAttemptCodec.TryDeserialize(text!, out var ledger, out var error)
                        ? new(YzCallAttemptFileStatus.Valid, ledger, null)
                        : new(YzCallAttemptFileStatus.Invalid, null, error ?? "yzcall-attempt-file-invalid");
            }
        }
    }

    public void Write(YzCallAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = YzCallAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json))
                throw new IOException("YzCall attempt write failed.");
        }
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "yzcall-attempt-file", out errorMessage);
            return lease is null ? null : new YzCallAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class YzCallAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal YzCallAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
