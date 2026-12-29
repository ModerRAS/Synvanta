using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Consumer-owned narrow port for the cyclic-story attempt workflow: lease, read and write only.</summary>
public interface ICyclicStoryAttemptStore : ICyclicStoryAttemptStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CyclicStoryAttemptLedger ledger);
}
