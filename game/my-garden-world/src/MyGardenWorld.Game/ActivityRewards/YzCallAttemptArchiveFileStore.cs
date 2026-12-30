using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// File-backed monthly archive for YzCall attempt ledgers moved out of the live ledger by
/// <see cref="YzCallAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner live-format store so read,
/// write and lease semantics stay identical. It never sends a request, observes a receipt or advances
/// a phase on its own.
/// </summary>
public sealed class YzCallAttemptArchiveFileStore : IYzCallAttemptStore
{
    private readonly YzCallAttemptFileStore _inner;

    public YzCallAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new YzCallAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public YzCallAttemptFileRead Read() => _inner.Read();

    public void Write(YzCallAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
