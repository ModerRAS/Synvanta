using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>
/// File-backed per-week archive for weekly-reward claim attempt ledgers moved out of the live
/// ledger by <see cref="WeeklyRewardClaimAttemptArchiveCoordinator"/>. It stores the exact same
/// JSON v1 ledger format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a
/// request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class WeeklyRewardClaimAttemptArchiveFileStore : IWeeklyRewardClaimAttemptStore
{
    private readonly WeeklyRewardClaimAttemptFileStore _inner;

    public WeeklyRewardClaimAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new WeeklyRewardClaimAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public WeeklyRewardClaimAttemptFileRead Read() => _inner.Read();

    public void Write(WeeklyRewardClaimAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}