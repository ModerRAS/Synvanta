using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Coordinator-facing narrow port for the main-task reward attempt ledger file.</summary>
public interface IMainTaskRewardAttemptStore
{
    MainTaskAttemptLedgerFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(MainTaskRewardAttemptLedgerState state);
}
