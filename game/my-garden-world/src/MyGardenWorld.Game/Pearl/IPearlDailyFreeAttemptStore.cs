using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Coordinator-facing narrow port for the pearl daily-free attempt ledger file.</summary>
public interface IPearlDailyFreeAttemptStore
{
    PearlDailyFreeAttemptFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    bool Write(PearlDailyFreeAttemptLedger ledger);
}
