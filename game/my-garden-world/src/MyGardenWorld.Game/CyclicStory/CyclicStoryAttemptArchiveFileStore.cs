using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// File-backed per-period archive for cyclic-story attempt ledgers moved out of the live
/// ledger by <see cref="CyclicStoryAttemptArchiveCoordinator"/>. It stores the exact same
/// JSON ledger format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a
/// request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class CyclicStoryAttemptArchiveFileStore : ICyclicStoryAttemptStore
{
    private readonly CyclicStoryAttemptFileStore _inner;

    public CyclicStoryAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new CyclicStoryAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public CyclicStoryAttemptFileRead Read() => _inner.Read();

    public void Write(CyclicStoryAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}