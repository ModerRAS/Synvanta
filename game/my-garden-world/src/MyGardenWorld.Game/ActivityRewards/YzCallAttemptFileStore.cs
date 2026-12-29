using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

public enum YzCallAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record YzCallAttemptFileRead(YzCallAttemptFileStatus Status, YzCallAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure YzCall attempt ledger, backed by the shared
/// <see cref="LedgerFileStoreEngine"/>. Never sends a request, observes a receipt or advances a
/// phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class YzCallAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public YzCallAttemptFileStore(string path)
    {
        _path = LedgerFileStoreEngine.NormalizePath(path);
    }

    public string FullPath => _path;

    public YzCallAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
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
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json))
                throw new IOException("YzCall attempt write failed.");
        }
    }

    public YzCallAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "yzcall-attempt-file", out error);
            return stream is null ? null : new YzCallAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class YzCallAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal YzCallAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
