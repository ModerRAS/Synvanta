using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Read-only consumer-owned port for the cyclic-story attempt file.</summary>
public interface ICyclicStoryAttemptStoreRead
{
    CyclicStoryAttemptFileRead Read();
}
