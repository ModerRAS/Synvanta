using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// File-backed archive for flower-art first-share ledgers moved out of the live ledger by
/// <see cref="FlowerArtFirstShareArchiveCoordinator"/>. It stores the exact same JSON v1 ledger
/// format as the live file store and delegates every operation to an inner
/// live-format store so read, write and lease semantics stay identical. It never sends a request,
/// observes a receipt or advances a phase on its own.
/// </summary>
public sealed class FlowerArtFirstShareArchiveFileStore : IFlowerArtFirstShareStore
{
    private readonly FlowerArtFirstShareFileStore _inner;

    public FlowerArtFirstShareArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new FlowerArtFirstShareFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public FlowerArtFirstShareFileRead Read() => _inner.Read();

    public void Write(FlowerArtFirstShareLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
