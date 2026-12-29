using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>Read-only coordinator/preflight-facing port for the weekly action cooldown file.</summary>
public interface IWeeklyRewardActionCooldownReadStore
{
    WeeklyRewardActionCooldownFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write-capable coordinator-facing port for the weekly action cooldown file.</summary>
public interface IWeeklyRewardActionCooldownStore : IWeeklyRewardActionCooldownReadStore
{
    void Write(WeeklyRewardActionCooldown cooldown);
}
