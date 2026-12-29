using MyGardenWorld.Rules.GardenLand;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.GardenLand;

public enum GardenLandActionAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record GardenLandActionAttemptFileRead(GardenLandActionAttemptFileStatus Status, GardenLandActionAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure garden-land action attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class GardenLandActionAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public GardenLandActionAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit garden-land action attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public GardenLandActionAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(GardenLandActionAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(GardenLandActionAttemptFileStatus.Invalid, null, "garden-land-action-attempt-file-read-failed");
                default:
                    return GardenLandActionAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(GardenLandActionAttemptFileStatus.Valid, Ledger, null)
                        : new(GardenLandActionAttemptFileStatus.Invalid, null, error ?? "garden-land-action-attempt-file-invalid");
            }
        }
    }

    public void Write(GardenLandActionAttemptLedger ledger)
    {
        var json = GardenLandActionAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public GardenLandActionAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "garden-land-action-attempt-file", out error);
            return stream is null ? null : new GardenLandActionAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class GardenLandActionAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal GardenLandActionAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
