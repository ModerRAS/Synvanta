using MyGardenWorld.Rules.FlowerRack;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.FlowerRack;

public enum FlowerRackSellAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerRackSellAttemptFileRead(FlowerRackSellAttemptFileStatus Status, FlowerRackSellAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure flower-rack sell attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FlowerRackSellAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerRackSellAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-rack sell attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerRackSellAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(FlowerRackSellAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(FlowerRackSellAttemptFileStatus.Invalid, null, "flower-rack-sell-attempt-file-read-failed");
                default:
                    return FlowerRackSellAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(FlowerRackSellAttemptFileStatus.Valid, Ledger, null)
                        : new(FlowerRackSellAttemptFileStatus.Invalid, null, error ?? "flower-rack-sell-attempt-file-invalid");
            }
        }
    }

    public void Write(FlowerRackSellAttemptLedger ledger)
    {
        var json = FlowerRackSellAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public FlowerRackSellAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "flower-rack-sell-attempt-file", out error);
            return stream is null ? null : new FlowerRackSellAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class FlowerRackSellAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal FlowerRackSellAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
