using MyGardenWorld.Rules.GardenWater;

using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.Waterwheel;

public enum WaterwheelBucketGenerationFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketGenerationFileRead(WaterwheelBucketGenerationFileStatus Status, WaterwheelBucketGenerationState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the waterwheel bucket generation timer state. Read and
/// Write never plan generations, claim buckets or select rewards.</summary>
public sealed class WaterwheelBucketGenerationFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WaterwheelBucketGenerationFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit bucket generation path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketGenerationFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(WaterwheelBucketGenerationFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(WaterwheelBucketGenerationFileStatus.Invalid, null, "waterwheel-generation-file-read-failed");
                default:
                    return WaterwheelBucketGenerationCodec.TryDeserialize(text!, out var state, out var error)
                        ? new(WaterwheelBucketGenerationFileStatus.Valid, state, null)
                        : new(WaterwheelBucketGenerationFileStatus.Invalid, null, error ?? "waterwheel-generation-file-invalid");
            }
        }
    }

    public void Write(WaterwheelBucketGenerationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = WaterwheelBucketGenerationCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public WaterwheelBucketGenerationFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "waterwheel-generation-ledger", out error);
            return stream is null ? null : new WaterwheelBucketGenerationFileLease(stream);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WaterwheelBucketGenerationFileLease : IDisposable
{
    private FileStream? _stream;
    internal WaterwheelBucketGenerationFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}