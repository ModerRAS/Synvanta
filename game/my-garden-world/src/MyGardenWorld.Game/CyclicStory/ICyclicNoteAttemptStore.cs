using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Consumer-owned narrow port for the cyclic-note attempt workflow: lease, read and write only.</summary>
public interface ICyclicNoteAttemptStore : ICyclicNoteAttemptStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CyclicNoteAttemptLedger ledger);
}
