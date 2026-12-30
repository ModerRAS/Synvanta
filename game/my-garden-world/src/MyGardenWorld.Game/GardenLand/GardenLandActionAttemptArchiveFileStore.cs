using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

/// <summary>
/// File-backed archive for garden-land action attempt ledgers moved out of the live ledger by
/// <see cref="GardenLandActionAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a request,
/// observes a receipt or advances a phase on its own.
/// </summary>
public sealed class GardenLandActionAttemptArchiveFileStore : IGardenLandActionAttemptStore
{
    private readonly GardenLandActionAttemptFileStore _inner;

    public GardenLandActionAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new GardenLandActionAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public GardenLandActionAttemptFileRead Read() => _inner.Read();

    public void Write(GardenLandActionAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
