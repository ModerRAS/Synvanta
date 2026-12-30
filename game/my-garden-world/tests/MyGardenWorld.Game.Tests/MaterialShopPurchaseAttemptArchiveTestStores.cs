using System.Collections.Immutable;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptFakeStore : IMaterialShopPurchaseAttemptStore
{
    private readonly object _gate = new();
    private bool _leased;
    public MaterialShopPurchaseAttemptLedger? Ledger { get; private set; }
    public bool ForceInvalid { get; set; }
    public int WriteCount { get; private set; }

    public MaterialShopPurchaseAttemptFileRead Read()
    {
        lock (_gate)
        {
            if (ForceInvalid) return new(MaterialShopPurchaseAttemptFileStatus.Invalid, null, "fake-invalid");
            return Ledger is null
                ? new(MaterialShopPurchaseAttemptFileStatus.Missing, null, null)
                : new(MaterialShopPurchaseAttemptFileStatus.Valid, Ledger, null);
        }
    }

    public void Write(MaterialShopPurchaseAttemptLedger ledger)
    {
        lock (_gate) { Ledger = ledger; WriteCount++; }
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            if (_leased) { errorMessage = "busy"; return null; }
            _leased = true; errorMessage = null;
            return new FakeLease(this);
        }
    }

    private sealed class FakeLease : ILedgerLease
    {
        private MaterialShopPurchaseAttemptFakeStore? _owner;
        public FakeLease(MaterialShopPurchaseAttemptFakeStore owner) => _owner = owner;
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            if (owner is null) return;
            lock (owner._gate) owner._leased = false;
        }
    }
}

public sealed class MaterialShopPurchaseAttemptFakeArchiveResolver : IMaterialShopPurchaseAttemptArchiveResolver
{
    private readonly Dictionary<string, MaterialShopPurchaseAttemptFakeStore> _shards = new(StringComparer.Ordinal);
    public MaterialShopPurchaseAttemptFakeStore StoreFor(string monthKey)
    {
        if (!_shards.TryGetValue(monthKey, out var store))
        {
            store = new MaterialShopPurchaseAttemptFakeStore();
            _shards[monthKey] = store;
        }
        return store;
    }
    public IMaterialShopPurchaseAttemptStore ForMonth(string monthKey) => StoreFor(monthKey);
    public IReadOnlyList<string> KnownMonthKeys() => _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    public void Seed(string monthKey, params MaterialShopPurchaseAttemptEntry[] entries) =>
        StoreFor(monthKey).Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(entries)));
}

public static class MaterialShopPurchaseAttemptArchiveTestData
{
    public static MaterialShopPurchaseAttemptEntry Entry(long id, string dayKey, long shopId, MaterialShopPurchaseAttemptPhase phase, int rejection = -1, long goldCost = 100) =>
        new(id, dayKey, shopId, goldCost, 100, phase, rejection);
}
