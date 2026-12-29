using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.Tests;

/// <summary>Substitute-backed coverage proving the customer-order coordinators run against the narrow ports
/// without a real file store: in-memory ledgers/snapshots plus a lease-busy fault flag.</summary>
public sealed class CustomerOrderStoreSubstituteTests
{
    private sealed class SubstituteLease : ILedgerLease
    {
        public void Dispose() { }
    }

    private sealed class SubstituteSubmitAttemptStore : ICustomerOrderSubmitAttemptStore
    {
        private CustomerOrderSubmitAttemptLedger? _ledger;
        public bool Busy { get; set; }

        public CustomerOrderSubmitAttemptFileRead Read() => _ledger is null
            ? new(CustomerOrderSubmitAttemptFileStatus.Missing, null, null)
            : new(CustomerOrderSubmitAttemptFileStatus.Valid, _ledger, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy) { errorMessage = "substitute-lease-busy"; return null; }
            errorMessage = null; return new SubstituteLease();
        }

        public void Write(CustomerOrderSubmitAttemptLedger ledger) => _ledger = ledger;
    }

    private sealed class SubstituteRejectCooldownStore : ICustomerOrderRejectCooldownStore
    {
        private CustomerOrderRejectCooldownSnapshot? _snapshot;
        public bool Busy { get; set; }
        public bool ReadOnlyFlag { get; set; }

        public CustomerOrderRejectCooldownFileRead Read() => _snapshot is null
            ? new(CustomerOrderRejectCooldownFileStatus.Missing, null, null)
            : new(CustomerOrderRejectCooldownFileStatus.Valid, _snapshot, null);

        public bool IsExistingReadOnlyFile() => ReadOnlyFlag;

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy) { errorMessage = "substitute-lease-busy"; return null; }
            errorMessage = null; return new SubstituteLease();
        }

        public void Write(CustomerOrderRejectCooldownSnapshot snapshot) => _snapshot = snapshot;
    }

    [Fact]
    public void Submit_reserve_and_duplicate_mapping_run_against_substitute()
    {
        var store = new SubstituteSubmitAttemptStore();
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved,
            CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
    }

    [Fact]
    public void Submit_lease_busy_maps_to_unavailable()
    {
        var store = new SubstituteSubmitAttemptStore { Busy = true };
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
    }

    [Fact]
    public void Reject_cooldown_inspect_runs_against_substitute_and_busy_maps_to_unavailable()
    {
        var store = new SubstituteRejectCooldownStore();
        var coord = new CustomerOrderRejectCooldownCoordinator(store);
        var inspected = coord.Inspect(7, 1000);
        Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, inspected.Status);
        Assert.False(inspected.Blocked);

        store.Busy = true;
        var busy = coord.Inspect(7, 1000);
        Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Unavailable, busy.Status);
        Assert.Equal("substitute-lease-busy", busy.Reason);
    }
}