using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>Coordinator-facing narrow port for the weekly reward claim attempt ledger file.</summary>
public interface IWeeklyRewardClaimAttemptStore
{
    WeeklyRewardClaimAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(WeeklyRewardClaimAttemptLedger ledger);
}
