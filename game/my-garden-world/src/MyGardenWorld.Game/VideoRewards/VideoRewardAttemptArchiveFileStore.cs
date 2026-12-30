using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

/// <summary>
/// Monthly video-reward attempt archive file store delegating to the live
/// <see cref="VideoRewardAttemptFileStore"/> implementation. Writes are void and
/// surface IO failures as exceptions for callers to map to Unavailable.
/// </summary>
public sealed class VideoRewardAttemptArchiveFileStore : IVideoRewardAttemptStore
{
    private readonly VideoRewardAttemptFileStore _inner;

    public VideoRewardAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new VideoRewardAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public VideoRewardAttemptFileRead Read() => _inner.Read();

    public void Write(VideoRewardAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
