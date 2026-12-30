using System.Collections.Immutable;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptInMemoryStore : IMaterialShopRefreshAttemptStore
{
    private MaterialShopRefreshAttemptLedger? _ledger;
    private bool _leased;
    public bool Wrote { get; private set; }
    public bool InvalidRead { get; set; }

    public MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptLedger? seed = null) => _ledger = seed;

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        if (InvalidRead) { ledger = MaterialShopRefreshAttemptLedger.Empty; return MaterialShopRefreshAttemptFileStoreReadStatus.Invalid; }
        if (_ledger is null) { ledger = MaterialShopRefreshAttemptLedger.Empty; return MaterialShopRefreshAttemptFileStoreReadStatus.Missing; }
        ledger = _ledger;
        return MaterialShopRefreshAttemptFileStoreReadStatus.Ok;
    }

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger) { _ledger = ledger; Wrote = true; return true; }

    public bool TryAcquireExclusiveLease(out ILedgerLease lease)
    {
        if (_leased) { lease = null!; return false; }
        _leased = true;
        lease = new ReleaseOnDispose(() => _leased = false);
        return true;
    }

    private sealed class ReleaseOnDispose(Action release) : ILedgerLease
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}

public static class MaterialShopRefreshAttemptTestLedger
{
    public static MaterialShopRefreshAttemptEntry Entry(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null, int cost = 0, long mrAfter = 1)
        => new(dayKey, refreshNo, cost, mrAfter, phase, rejection);

    public static MaterialShopRefreshAttemptLedger LedgerOf(params MaterialShopRefreshAttemptEntry[] entries) => new(entries.ToImmutableArray());
}