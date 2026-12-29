using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Coordinator-facing narrow port for the main-task reward round budget file.</summary>
public interface IMainTaskRewardRoundStore
{
    MainTaskRewardRoundFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(MainTaskRewardRoundState state);
}
