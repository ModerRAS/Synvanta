using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>Consumer-owned read-only port for the YzCall attempt ledger. Exposes only the read operation the
/// plain preflight uses; it deliberately has no Write, lease or path surface.</summary>
public interface IYzCallAttemptReadStore
{
    YzCallAttemptFileRead Read();
}

/// <summary>Read-only port under an exclusive lease: the leased preflight and receipt evaluator read the
/// ledger while holding the cooperative lease, without any write surface.</summary>
public interface IYzCallAttemptLeasedReadStore : IYzCallAttemptReadStore
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write port for the YzCall attempt coordination workflow, extending the leased-read port with
/// the single write operation the coordinator uses.</summary>
public interface IYzCallAttemptStore : IYzCallAttemptLeasedReadStore
{
    void Write(YzCallAttemptLedger ledger);
}