using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// File-backed monthly archive for resident-milestone attempt ledgers moved out of the live ledger by
/// <see cref="ResidentMilestoneAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner live-format store so read,
/// write and lease semantics stay identical. It never sends a request, observes a receipt or advances
/// a phase on its own.
/// </summary>
public sealed class ResidentMilestoneAttemptArchiveFileStore : IResidentMilestoneAttemptStore
{
    private readonly ResidentMilestoneAttemptFileStore _inner;

    public ResidentMilestoneAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new ResidentMilestoneAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public ResidentMilestoneAttemptFileRead Read() => _inner.Read();

    public void Write(ResidentMilestoneAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}