using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

/// <summary>Read-only consumer-owned port for the garden-land harvest attempt ledger: only the read
/// operation a read-only consumer uses; no Write, no lease acquisition and no FullPath.</summary>
public interface IGardenLandHarvestAttemptStoreRead
{
    GardenLandHarvestAttemptFileRead Read();
}
