using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Consumer-owned narrow port for the flower-upgrade rejection-cooldown workflow. It exposes
/// only the storage operations the workflow actually uses (Read, Write, the two explicit recording
/// transitions and the leased reader); concrete file/memory implementations depend on this contract
/// rather than callers depending on an implementation.</summary>
public interface IFlowerUpgradeGuardCooldownStore
{
    FlowerUpgradeCooldownFileRead Read();

    void Write(FlowerUpgradeRejectionCooldown cooldown);

    FlowerUpgradeCooldownOperation RecordBusinessRejection(long nowUnixMs, long configuredCooldownMilliseconds);

    FlowerUpgradeCooldownOperation RecordAuthoritativeSuccess();

    IFlowerUpgradeGuardCooldownReader AsReader();
}
