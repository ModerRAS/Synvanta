using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Consumer-owned narrow port for the cyclic-note reward evidence sidecar used by the attempt coordinator.
/// ParentDirectoryExists encapsulates the parent-directory probe so consumers never touch System.IO or the store path.
/// Only the coordinator's write/archive flows use this store, so there is no separate read-only role.</summary>
public interface ICyclicNoteRewardEvidenceStore
{
    CyclicNoteRewardEvidenceFileRead Read();
    bool ParentDirectoryExists();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CyclicNoteRewardClaimEvidence evidence);
}
