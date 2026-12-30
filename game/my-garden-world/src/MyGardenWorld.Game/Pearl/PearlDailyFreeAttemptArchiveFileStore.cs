using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>
/// File-backed archive for pearl daily-free attempt ledgers moved out of the live ledger by
/// <see cref="PearlDailyFreeAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner live-format store so
/// read, write and lease semantics stay identical. It never sends a request, observes a receipt
/// or advances a phase on its own.
/// </summary>
public sealed class PearlDailyFreeAttemptArchiveFileStore : IPearlDailyFreeAttemptStore
{
    private readonly PearlDailyFreeAttemptFileStore _inner;

    public PearlDailyFreeAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new PearlDailyFreeAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public PearlDailyFreeAttemptFileRead Read() => _inner.Read();

    public bool Write(PearlDailyFreeAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}