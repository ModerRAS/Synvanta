using MyGardenWorld.Rules.PalaceOrders;

using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskRewardRoundFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MainTaskRewardRoundFileRead(MainTaskRewardRoundFileStatus Status, MainTaskRewardRoundState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the main-task reward round budget. Read and Write never
/// reserve, settle, roll or dispatch claims.</summary>
public sealed class MainTaskRewardRoundFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MainTaskRewardRoundFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit round budget path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public MainTaskRewardRoundFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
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
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public MainTaskRewardRoundFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "main-task-round-ledger", out error);
            return stream is null ? null : new MainTaskRewardRoundFileLease(stream);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MainTaskRewardRoundFileLease : IDisposable
{
    private FileStream? _stream;
    internal MainTaskRewardRoundFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}