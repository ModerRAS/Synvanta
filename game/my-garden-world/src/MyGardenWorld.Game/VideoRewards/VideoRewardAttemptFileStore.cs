using MyGardenWorld.Rules.VideoRewards;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.VideoRewards;

public enum VideoRewardAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record VideoRewardAttemptFileRead(VideoRewardAttemptFileStatus Status, VideoRewardAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure video-reward attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class VideoRewardAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public VideoRewardAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit video-reward attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public VideoRewardAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(VideoRewardAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(VideoRewardAttemptFileStatus.Invalid, null, "video-reward-attempt-file-read-failed");
                default:
                    return VideoRewardAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(VideoRewardAttemptFileStatus.Valid, Ledger, null)
                        : new(VideoRewardAttemptFileStatus.Invalid, null, error ?? "video-reward-attempt-file-invalid");
            }
        }
    }

    public void Write(VideoRewardAttemptLedger ledger)
    {
        var json = VideoRewardAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public VideoRewardAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "video-reward-attempt-file", out error);
            return stream is null ? null : new VideoRewardAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class VideoRewardAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal VideoRewardAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
