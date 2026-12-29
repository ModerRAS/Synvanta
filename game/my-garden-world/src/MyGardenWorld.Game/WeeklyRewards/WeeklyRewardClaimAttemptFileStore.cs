using MyGardenWorld.Rules.WeeklyRewards;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardClaimAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WeeklyRewardClaimAttemptFileRead(WeeklyRewardClaimAttemptFileStatus Status, WeeklyRewardClaimAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure weekly-reward claim attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class WeeklyRewardClaimAttemptFileStore : IWeeklyRewardClaimAttemptStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public WeeklyRewardClaimAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly-reward claim attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public WeeklyRewardClaimAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(WeeklyRewardClaimAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(WeeklyRewardClaimAttemptFileStatus.Invalid, null, "weekly-reward-claim-attempt-file-read-failed");
                default:
                    return WeeklyRewardClaimAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(WeeklyRewardClaimAttemptFileStatus.Valid, Ledger, null)
                        : new(WeeklyRewardClaimAttemptFileStatus.Invalid, null, error ?? "weekly-reward-claim-attempt-file-invalid");
            }
        }
    }

    public void Write(WeeklyRewardClaimAttemptLedger ledger)
    {
        var json = WeeklyRewardClaimAttemptCodec.Serialize(ledger);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "weekly-reward-claim-attempt-file", out errorMessage);
            return lease is null ? null : new WeeklyRewardClaimAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class WeeklyRewardClaimAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal WeeklyRewardClaimAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
