using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Substitute-backed tests proving the BenefitBox draw-attempt and failure-cooldown coordinators depend
/// only on the consumer-owned narrow store ports, not on the concrete file stores. The in-memory
/// substitutes reproduce the file stores' read/lease/write contract, including busy-lease and
/// write-failure behaviour.
/// </summary>
public sealed class BenefitBoxStoreSubstituteTests
{
    private sealed class InMemoryDrawAttemptStore : IBenefitBoxDrawAttemptStore
    {
        private BenefitBoxDrawAttemptLedger? _ledger;
        private bool _leaseHeld;

        public bool FailWrite { get; set; }

        public BenefitBoxDrawAttemptFileRead Read() => _ledger is null
            ? new(BenefitBoxDrawAttemptFileStatus.Missing, null, null)
            : new(BenefitBoxDrawAttemptFileStatus.Valid, _ledger, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld)
            {
                errorMessage = "substitute-lease-busy";
                return null;
            }
            _leaseHeld = true;
            errorMessage = null;
            return new MemoryLease(this);
        }

        public bool Write(BenefitBoxDrawAttemptLedger? ledger)
        {
            if (FailWrite) return false;
            _ledger = ledger;
            return true;
        }

        private sealed class MemoryLease(InMemoryDrawAttemptStore owner) : ILedgerLease
        {
            private bool _released;

            public void Dispose()
            {
                if (_released) return;
                _released = true;
                owner._leaseHeld = false;
            }
        }
    }

    private sealed class InMemoryCooldownStore : IBenefitBoxFailureCooldownStore
    {
        private BenefitBoxFailureCooldown? _cooldown;
        private bool _leaseHeld;

        public bool FailWrite { get; set; }

        public BenefitBoxFailureCooldownFileRead Read() => _cooldown is null
            ? new(BenefitBoxFailureCooldownFileStatus.Missing, null, null)
            : new(BenefitBoxFailureCooldownFileStatus.Valid, _cooldown, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld)
            {
                errorMessage = "substitute-lease-busy";
                return null;
            }
            _leaseHeld = true;
            errorMessage = null;
            return new MemoryLease(this);
        }

        public void Write(BenefitBoxFailureCooldown cooldown)
        {
            if (FailWrite) throw new IOException("substitute-write-failure");
            _cooldown = cooldown;
        }

        private sealed class MemoryLease(InMemoryCooldownStore owner) : ILedgerLease
        {
            private bool _released;

            public void Dispose()
            {
                if (_released) return;
                _released = true;
                owner._leaseHeld = false;
            }
        }
    }

    [Fact]
    public void Draw_coordinator_reserves_marks_pending_and_confirms_through_substitute_store()
    {
        var store = new InMemoryDrawAttemptStore();

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-27", 1, 1_767_000_000_000));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Pending,
            BenefitBoxDrawAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Confirmed,
            BenefitBoxDrawAttemptCoordinator.MarkConfirmed(store, 1));

        var read = store.Read();
        Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, read.Status);
        var entry = Assert.Single(read.Ledger!.Entries);
        Assert.Equal(BenefitBoxDrawAttemptPhase.Confirmed, entry.Phase);
    }

    [Fact]
    public void Draw_coordinator_maps_held_lease_to_unavailable_through_substitute_store()
    {
        var store = new InMemoryDrawAttemptStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-27", 1, 1_767_000_000_000));
        Assert.Equal(BenefitBoxDrawAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void Draw_coordinator_maps_write_failure_to_unavailable_through_substitute_store()
    {
        var store = new InMemoryDrawAttemptStore { FailWrite = true };

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-27", 1, 1_767_000_000_000));
        Assert.Equal(BenefitBoxDrawAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void Cooldown_coordinator_records_failure_and_clears_on_success_through_substitute_store()
    {
        var store = new InMemoryCooldownStore();

        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied,
            BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_767_000_000_000));
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Valid, store.Read().Status);

        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied,
            BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        var cleared = store.Read();
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Valid, cleared.Status);
        Assert.Equal(BenefitBoxFailureCooldown.Empty, cleared.Cooldown);
    }

    [Fact]
    public void Cooldown_coordinator_maps_held_lease_to_unavailable_through_substitute_store()
    {
        var store = new InMemoryCooldownStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable,
            BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_767_000_000_000));
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Missing, store.Read().Status);
    }
}