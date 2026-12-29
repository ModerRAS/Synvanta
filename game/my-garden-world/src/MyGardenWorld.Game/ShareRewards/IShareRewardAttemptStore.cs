using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

/// <summary>Coordinator-facing narrow port for the share attempt ledger file.</summary>
public interface IShareRewardAttemptStore
{
    ShareRewardAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(ShareRewardAttemptLedger state);
}
