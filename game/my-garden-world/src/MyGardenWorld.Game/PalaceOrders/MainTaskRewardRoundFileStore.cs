using MyGardenWorld.Rules.PalaceOrders;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskRewardRoundFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MainTaskRewardRoundFileRead(MainTaskRewardRoundFileStatus Status, MainTaskRewardRoundState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the main-task reward round budget. Read and Write never
/// reserve, settle, roll or dispatch claims.</summary>
public sealed class MainTaskRewardRoundFileStore : IMainTaskRewardRoundStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public MainTaskRewardRoundFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit round budget path is required.", nameof(path));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public MainTaskRewardRoundFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(MainTaskRewardRoundFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(MainTaskRewardRoundFileStatus.Invalid, null, "main-task-round-file-read-failed");
                default:
                    return MainTaskRewardRoundCodec.TryDeserialize(text!, out var state, out var error)
                        ? new(MainTaskRewardRoundFileStatus.Valid, state, null)
                        : new(MainTaskRewardRoundFileStatus.Invalid, null, error ?? "main-task-round-file-invalid");
            }
        }
    }

    public void Write(MainTaskRewardRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = MainTaskRewardRoundCodec.Serialize(state);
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
            var lease = _storage.TryAcquireExclusiveLock(_path, "main-task-round-ledger", out errorMessage);
            return lease is null ? null : new MainTaskRewardRoundFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MainTaskRewardRoundFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal MainTaskRewardRoundFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}