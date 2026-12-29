using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// File-backed archive for flower-rack sell attempt ledgers whose entries have been moved out of the
/// live ledger by <see cref="FlowerRackSellAttemptArchiveCoordinator"/>. It stores the exact same
/// JSON v1 ledger format as <see cref="FlowerRackSellAttemptFileStore"/> and delegates every operation
/// to an inner live-format store so read, write and lease semantics stay identical. It never sends a
/// request, observes a receipt or advances a phase on its own.
/// </summary>
public sealed class FlowerRackSellAttemptArchiveFileStore : IFlowerRackSellAttemptStore
{
    private readonly FlowerRackSellAttemptFileStore _inner;

    public FlowerRackSellAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new FlowerRackSellAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public FlowerRackSellAttemptFileRead Read() => _inner.Read();

    public void Write(FlowerRackSellAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}