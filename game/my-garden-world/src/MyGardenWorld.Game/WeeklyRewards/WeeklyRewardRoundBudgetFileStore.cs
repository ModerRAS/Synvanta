using MyGardenWorld.Rules.WeeklyRewards;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardRoundBudgetFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WeeklyRewardRoundBudgetFileRead(WeeklyRewardRoundBudgetFileStatus Status, WeeklyRewardRoundState? State, string? Error);

/// <summary>
/// Explicit-path JSON storage for one pure weekly/growth round budget. No phase is advanced, no claim is dispatched
/// and no evidence is verified here. Optional OS leases only constrain cooperating callers; Write does not take one.
/// </summary>
public sealed class WeeklyRewardRoundBudgetFileStore : IWeeklyRewardRoundBudgetStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public WeeklyRewardRoundBudgetFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly round budget path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public WeeklyRewardRoundBudgetFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(WeeklyRewardRoundBudgetFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(WeeklyRewardRoundBudgetFileStatus.Invalid, null, "weekly-round-file-read-failed");
                default:
                    return WeeklyRewardRoundBudgetCodec.TryDeserialize(text!, out var State, out var error)
                        ? new(WeeklyRewardRoundBudgetFileStatus.Valid, State, null)
                        : new(WeeklyRewardRoundBudgetFileStatus.Invalid, null, error ?? "weekly-round-file-invalid");
            }
        }
    }

    public void Write(WeeklyRewardRoundState state)
    {
        var json = WeeklyRewardRoundBudgetCodec.Serialize(state);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "weekly-round-file", out errorMessage);
            return lease is null ? null : new WeeklyRewardRoundBudgetFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling-file lock. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WeeklyRewardRoundBudgetFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal WeeklyRewardRoundBudgetFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
