using MyGardenWorld.Rules.PalaceOrders;

using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskAttemptLedgerFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MainTaskAttemptLedgerFileRead(MainTaskAttemptLedgerFileStatus Status, MainTaskRewardAttemptLedgerState? State, string? Error);

/// <summary>
/// Explicit-path storage for the pure ordered per-task reward attempt ledger. No attempt is added, no task is
/// rewarded and no evidence is confirmed here. Optional OS leases are cooperative; Write never acquires one.
/// </summary>
public sealed class MainTaskRewardAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MainTaskRewardAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit main-task attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public MainTaskAttemptLedgerFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(MainTaskAttemptLedgerFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(MainTaskAttemptLedgerFileStatus.Invalid, null, "main-task-attempt-file-read-failed");
                default:
                    return MainTaskRewardAttemptCodec.TryDeserialize(text!, out var state, out var error)
                        ? new(MainTaskAttemptLedgerFileStatus.Valid, state, null)
                        : new(MainTaskAttemptLedgerFileStatus.Invalid, null, error ?? "main-task-attempt-file-invalid");
            }
        }
    }

    public void Write(MainTaskRewardAttemptLedgerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = MainTaskRewardAttemptCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public MainTaskAttemptLedgerFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "main-task-attempt-file", out error);
            return stream is null ? null : new MainTaskAttemptLedgerFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling-lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MainTaskAttemptLedgerFileLease : IDisposable
{
    private FileStream? _stream;
    internal MainTaskAttemptLedgerFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
