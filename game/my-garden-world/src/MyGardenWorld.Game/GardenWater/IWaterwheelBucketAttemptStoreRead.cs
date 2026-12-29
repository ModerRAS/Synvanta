using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>Read-only consumer-owned port for the waterwheel bucket attempt ledger: only the read
/// operation a read-only consumer uses; no Write, no lease acquisition and no FullPath.</summary>
public interface IWaterwheelBucketAttemptStoreRead
{
    WaterwheelBucketAttemptFileRead Read();
}
