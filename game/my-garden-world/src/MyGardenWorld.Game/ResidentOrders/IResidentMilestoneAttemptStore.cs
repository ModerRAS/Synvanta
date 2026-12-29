using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>Coordinator-facing narrow port for the resident-milestone attempt ledger file.</summary>
public interface IResidentMilestoneAttemptStore
{
    ResidentMilestoneAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(ResidentMilestoneAttemptLedger ledger);
}
