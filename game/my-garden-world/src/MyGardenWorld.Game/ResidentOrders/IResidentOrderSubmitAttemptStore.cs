using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>Coordinator-facing narrow port for the resident-order submit attempt ledger file.</summary>
public interface IResidentOrderSubmitAttemptStore
{
    ResidentOrderSubmitAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(ResidentOrderSubmitAttemptLedger ledger);
}
