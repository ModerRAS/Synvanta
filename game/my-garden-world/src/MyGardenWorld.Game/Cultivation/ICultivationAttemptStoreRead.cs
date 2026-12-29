using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

/// <summary>Read-only consumer-owned port for cultivation attempt preflights that only read the persisted state.</summary>
public interface ICultivationAttemptStoreRead
{
    CultivationAttemptFileRead Read();
}
