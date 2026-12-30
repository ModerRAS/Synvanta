using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// File-backed per-period archive for cyclic-note attempt ledgers moved out of the live
/// ledger by <see cref="CyclicNoteAttemptArchiveCoordinator"/>. It stores the exact same
/// JSON ledger format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a
/// request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class CyclicNoteAttemptArchiveFileStore : ICyclicNoteAttemptStore
{
    private readonly CyclicNoteAttemptFileStore _inner;

    public CyclicNoteAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new CyclicNoteAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public CyclicNoteAttemptFileRead Read() => _inner.Read();

    public void Write(CyclicNoteAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}