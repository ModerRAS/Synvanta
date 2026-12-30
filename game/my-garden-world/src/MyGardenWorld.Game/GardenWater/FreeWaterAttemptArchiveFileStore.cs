using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>
/// File-backed archive for free-water attempt ledgers moved out of the live ledger by
/// <see cref="FreeWaterAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner live-format store so
/// read, write and lease semantics stay identical. Write keeps the live store's bool contract.
/// It never sends a request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class FreeWaterAttemptArchiveFileStore : IFreeWaterAttemptStore
{
    private readonly FreeWaterAttemptFileStore _inner;

    public FreeWaterAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new FreeWaterAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public FreeWaterAttemptFileRead Read() => _inner.Read();

    public bool Write(FreeWaterAttemptLedger? ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
