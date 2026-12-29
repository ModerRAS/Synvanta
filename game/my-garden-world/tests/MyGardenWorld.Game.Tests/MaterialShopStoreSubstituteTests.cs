using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Host.Tests;

/// <summary>Fault-injectable in-memory substitutes for the MaterialShop narrow ports: prove both
/// coordinators run against the interfaces without any file system, mirroring the real stores'
/// observable statuses and lock-busy mapping.</summary>
public sealed class InMemoryMaterialShopPurchaseAttemptStore : IMaterialShopPurchaseAttemptStore
{
    private MaterialShopPurchaseAttemptLedger? _ledger;
    private bool _leaseHeld;

    public bool ForceInvalid { get; set; }

    public MaterialShopPurchaseAttemptFileRead Read()
    {
        if (ForceInvalid) return new(MaterialShopPurchaseAttemptFileStatus.Invalid, null, "material-shop-purchase-attempt-file-invalid");
        return _ledger is null
            ? new(MaterialShopPurchaseAttemptFileStatus.Missing, null, null)
            : new(MaterialShopPurchaseAttemptFileStatus.Valid, _ledger, null);
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        if (_leaseHeld)
        {
            errorMessage = "material-shop-purchase-attempt-file-lock-busy";
            return null;
        }
        _leaseHeld = true;
        errorMessage = null;
        return new SubstituteLease(() => _leaseHeld = false);
    }

    public void Write(MaterialShopPurchaseAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        _ledger = ledger;
    }

    private sealed class SubstituteLease(Action release) : ILedgerLease
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}

public sealed class InMemoryMaterialShopRefreshAttemptStore : IMaterialShopRefreshAttemptStore
{
    private MaterialShopRefreshAttemptLedger? _ledger;
    private bool _leaseHeld;

    public bool ForceInvalid { get; set; }
    public bool FailWrite { get; set; }

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        if (ForceInvalid)
        {
            ledger = MaterialShopRefreshAttemptLedger.Empty;
            return MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
        }
        if (_ledger is null)
        {
            ledger = MaterialShopRefreshAttemptLedger.Empty;
            return MaterialShopRefreshAttemptFileStoreReadStatus.Missing;
        }
        ledger = _ledger;
        return MaterialShopRefreshAttemptFileStoreReadStatus.Ok;
    }

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger)
    {
        if (FailWrite) return false;
        _ledger = ledger;
        return true;
    }

    public bool TryAcquireExclusiveLease(out ILedgerLease lease)
    {
        if (_leaseHeld)
        {
            lease = null!;
            return false;
        }
        _leaseHeld = true;
        lease = new SubstituteLease(() => _leaseHeld = false);
        return true;
    }

    private sealed class SubstituteLease(Action release) : ILedgerLease
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}

public sealed class MaterialShopStoreSubstituteTests
{
    [Fact]
    public void Purchase_coordinator_reserve_pending_confirmed_run_on_substitute()
    {
        var store = new InMemoryMaterialShopPurchaseAttemptStore();
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Pending,
            MaterialShopPurchaseAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Confirmed,
            MaterialShopPurchaseAttemptCoordinator.MarkConfirmed(store, 1));
        Assert.Equal(MaterialShopPurchaseAttemptFileStatus.Valid, store.Read().Status);
    }

    [Fact]
    public void Purchase_coordinator_maps_busy_lease_and_invalid_to_unavailable_on_substitute()
    {
        var store = new InMemoryMaterialShopPurchaseAttemptStore();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        held.Dispose();
        store.ForceInvalid = true;
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
    }

    [Fact]
    public void Refresh_coordinator_reserve_pending_confirmed_run_on_substitute()
    {
        var coordinator = new MaterialShopRefreshAttemptCoordinator(new InMemoryMaterialShopRefreshAttemptStore());
        Assert.True(coordinator.Reserve("2026-12-28", 1, 0, 1).Success);
        Assert.True(coordinator.MarkPending("2026-12-28", 1).Success);
        Assert.True(coordinator.MarkConfirmed("2026-12-28", 1).Success);
    }

    [Fact]
    public void Refresh_coordinator_maps_busy_lease_invalid_and_failed_write_on_substitute()
    {
        var store = new InMemoryMaterialShopRefreshAttemptStore();
        var coordinator = new MaterialShopRefreshAttemptCoordinator(store);
        Assert.True(coordinator.Reserve("2026-12-28", 1, 0, 1).Success);

        Assert.True(store.TryAcquireExclusiveLease(out var held));
        var busy = coordinator.MarkPending("2026-12-28", 1);
        Assert.False(busy.Success);
        Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Unavailable, busy.Status);
        Assert.Equal("material-shop-refresh-attempt-file-lock-busy", busy.Reason);
        held.Dispose();

        store.ForceInvalid = true;
        var invalid = coordinator.MarkPending("2026-12-28", 1);
        Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Unavailable, invalid.Status);
        Assert.Equal("material-shop-refresh-attempt-file-unavailable", invalid.Reason);
        store.ForceInvalid = false;

        store.FailWrite = true;
        var failed = coordinator.MarkPending("2026-12-28", 1);
        Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Unavailable, failed.Status);
        Assert.Equal("material-shop-refresh-attempt-file-readback-mismatch", failed.Reason);
    }
}