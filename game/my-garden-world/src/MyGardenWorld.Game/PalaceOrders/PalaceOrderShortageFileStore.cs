using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.PalaceOrders;

public enum PalaceOrderShortageFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PalaceOrderShortageFileRead(PalaceOrderShortageFileStatus Status, PalaceOrderShortageRecord? Record, string? Error);

/// <summary>Explicit-path atomic file storage for the palace order shortage record. Read and Write never
/// record shortages, evaluate recovery or submit orders.</summary>
public sealed class PalaceOrderShortageFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PalaceOrderShortageFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit palace shortage path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public PalaceOrderShortageFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(PalaceOrderShortageFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(PalaceOrderShortageFileStatus.Invalid, null, "palace-shortage-file-read-failed");
                default:
                    return PalaceOrderShortageCodec.TryDeserialize(text!, out var Record, out var error)
                        ? new(PalaceOrderShortageFileStatus.Valid, Record, null)
                        : new(PalaceOrderShortageFileStatus.Invalid, null, error ?? "palace-shortage-file-invalid");
            }
        }
    }

    public void Write(PalaceOrderShortageRecord? record)
    {
        var json = PalaceOrderShortageCodec.Serialize(record);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public PalaceOrderShortageFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "palace-shortage-ledger", out error);
            return stream is null ? null : new PalaceOrderShortageFileLease(stream);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class PalaceOrderShortageFileLease : IDisposable
{
    private FileStream? _stream;
    internal PalaceOrderShortageFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
