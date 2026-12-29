using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Coordinator-facing narrow port for the pearl hire attempt ledger file.</summary>
public interface IPearlHireAttemptStore
{
    PearlHireAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(PearlHireAttemptLedger ledger);
}
