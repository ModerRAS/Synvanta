using MyGardenWorld.Rules.BenefitBox;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.BenefitBox;

public enum BenefitBoxDrawAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record BenefitBoxDrawAttemptFileRead(BenefitBoxDrawAttemptFileStatus Status, BenefitBoxDrawAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure benefit-box draw attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class BenefitBoxDrawAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public BenefitBoxDrawAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit benefit-box draw attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public BenefitBoxDrawAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(BenefitBoxDrawAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(BenefitBoxDrawAttemptFileStatus.Invalid, null, "benefit-box-draw-attempt-file-read-failed");
                default:
                    return BenefitBoxDrawAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(BenefitBoxDrawAttemptFileStatus.Valid, Ledger, null)
                        : new(BenefitBoxDrawAttemptFileStatus.Invalid, null, error ?? "benefit-box-draw-attempt-file-read-failed");
            }
        }
    }

    public bool Write(BenefitBoxDrawAttemptLedger? ledger)
    {
        if (ledger is null) return false;
        var json = BenefitBoxDrawAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            return _storage.TryWriteTextAtomic(_path, json);
        }
    }

    public BenefitBoxDrawAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "benefit-box-draw-attempt-file", out error);
            return lease is null ? null : new BenefitBoxDrawAttemptFileLease(lease);
        }
    }
}

public sealed class BenefitBoxDrawAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal BenefitBoxDrawAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
