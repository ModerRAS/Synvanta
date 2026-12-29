using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Consumer-owned narrow port for the material-shop purchase coordination workflow. Exposes only
/// the storage operations the coordinator actually uses; concrete file/memory implementations depend on
/// this contract rather than the coordinator depending on an implementation.</summary>
public interface IMaterialShopPurchaseAttemptStore
{
    MaterialShopPurchaseAttemptFileRead Read();

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(MaterialShopPurchaseAttemptLedger ledger);
}
