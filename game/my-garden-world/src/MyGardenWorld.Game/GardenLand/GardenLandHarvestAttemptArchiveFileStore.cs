using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

/// <summary>
/// File-backed archive for garden-land harvest attempt ledgers moved out of the live ledger by
/// <see cref="GardenLandHarvestAttemptArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a request,
/// observes a receipt or advances a phase on its own.
/// </summary>
public sealed class GardenLandHarvestAttemptArchiveFileStore : IGardenLandHarvestAttemptStore
{
    private readonly GardenLandHarvestAttemptFileStore _inner;

    public GardenLandHarvestAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new GardenLandHarvestAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public GardenLandHarvestAttemptFileRead Read() => _inner.Read();

    public void Write(GardenLandHarvestAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}