using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

/// <summary>Consumer-owned narrow port for the video-reward attempt coordination workflow. It exposes
/// only the storage operations the coordinator actually uses (Read, Write and exclusive-lease
/// acquisition); concrete file/memory implementations depend on this contract rather than the
/// coordinator depending on an implementation.</summary>
public interface IVideoRewardAttemptStore
{
    VideoRewardAttemptFileRead Read();

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(VideoRewardAttemptLedger ledger);
}
