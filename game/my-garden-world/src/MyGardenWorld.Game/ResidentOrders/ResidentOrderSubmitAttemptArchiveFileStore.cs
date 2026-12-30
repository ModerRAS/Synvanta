using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

public sealed class ResidentOrderSubmitAttemptArchiveFileStore : IResidentOrderSubmitAttemptStore
{
    private readonly ResidentOrderSubmitAttemptFileStore _inner;

    public ResidentOrderSubmitAttemptArchiveFileStore(string path, IAtomicLedgerStorage storage)
        => _inner = new ResidentOrderSubmitAttemptFileStore(path, storage);

    public string FullPath => _inner.FullPath;

    public ResidentOrderSubmitAttemptFileRead Read() => _inner.Read();

    public void Write(ResidentOrderSubmitAttemptLedger ledger) => _inner.Write(ledger);

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage) => _inner.TryAcquireExclusiveLease(out errorMessage);
}
