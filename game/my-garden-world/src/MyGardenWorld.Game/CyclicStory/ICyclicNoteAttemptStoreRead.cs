using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Read-only consumer-owned port for the cyclic-note attempt file.</summary>
public interface ICyclicNoteAttemptStoreRead
{
    CyclicNoteAttemptFileRead Read();
}
