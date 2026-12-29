using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

/// <summary>Read-only consumer-owned port for cultivation cooldown preflights that only read the persisted ledger.</summary>
public interface ICultivationCooldownStoreRead
{
    CultivationCooldownFileRead Read();
}
