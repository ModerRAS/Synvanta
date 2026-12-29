using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>Read-only coordinator/preflight-facing port for the weekly round budget file.</summary>
public interface IWeeklyRewardRoundBudgetReadStore
{
    WeeklyRewardRoundBudgetFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write-capable coordinator-facing port for the weekly round budget file.</summary>
public interface IWeeklyRewardRoundBudgetStore : IWeeklyRewardRoundBudgetReadStore
{
    void Write(WeeklyRewardRoundState state);
}
