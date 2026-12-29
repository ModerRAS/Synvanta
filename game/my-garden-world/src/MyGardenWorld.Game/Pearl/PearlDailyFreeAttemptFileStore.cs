using MyGardenWorld.Rules.Pearl;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.Pearl;

public enum PearlDailyFreeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PearlDailyFreeAttemptFileRead(PearlDailyFreeAttemptFileStatus Status, PearlDailyFreeAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure pearl daily-free attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class PearlDailyFreeAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PearlDailyFreeAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit pearl daily-free attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public PearlDailyFreeAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(PearlDailyFreeAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(PearlDailyFreeAttemptFileStatus.Invalid, null, "pearl-daily-free-attempt-file-read-failed");
                default:
                    return PearlDailyFreeAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(PearlDailyFreeAttemptFileStatus.Valid, Ledger, null)
                        : new(PearlDailyFreeAttemptFileStatus.Invalid, null, error);
            }
        }
    }

    public bool Write(PearlDailyFreeAttemptLedger? ledger)
    {
        if (ledger is null) return false;
        var json = PearlDailyFreeAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            return LedgerFileStoreEngine.TryWriteTextAtomic(_path, json);
        }
    }

    public PearlDailyFreeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "pearl-daily-free-attempt-file", out error);
            return stream is null ? null : new PearlDailyFreeAttemptFileLease(stream);
        }
    }
}

public sealed class PearlDailyFreeAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal PearlDailyFreeAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
