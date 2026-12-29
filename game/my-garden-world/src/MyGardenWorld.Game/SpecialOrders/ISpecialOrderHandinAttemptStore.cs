using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

/// <summary>Coordinator-facing narrow port for the special-order hand-in attempt ledger file.</summary>
public interface ISpecialOrderHandinAttemptStore
{
    SpecialOrderHandinAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(SpecialOrderHandinAttemptLedger ledger);
}
