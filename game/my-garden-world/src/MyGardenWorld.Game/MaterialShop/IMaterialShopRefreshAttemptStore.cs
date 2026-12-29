using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Consumer-owned narrow port for the material-shop refresh coordination workflow. Keeps the
/// original store's bool/out-lease shape (no error-message parameter) while generalizing the lease to
/// <see cref="ILedgerLease"/> so implementations are not exposed through a concrete lease type; concrete
/// file/memory implementations depend on this contract rather than the coordinator depending on an
/// implementation.</summary>
public interface IMaterialShopRefreshAttemptStore
{
    MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger);

    bool TryWrite(MaterialShopRefreshAttemptLedger ledger);

    /// <summary>Acquires the workflow-wide exclusive lease; returning false means busy/unavailable.</summary>
    bool TryAcquireExclusiveLease(out ILedgerLease lease);
}
