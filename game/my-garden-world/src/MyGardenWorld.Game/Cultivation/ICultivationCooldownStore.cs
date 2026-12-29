using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

/// <summary>Consumer-owned narrow port for the cultivation cooldown coordination workflow: lease, read and write only.</summary>
public interface ICultivationCooldownStore : ICultivationCooldownStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CultivationCooldownLedger ledger);
}
