using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandActionAttemptCoordinatorTests
{
    private static GardenLandActionAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "garden-land-action-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandActionAttemptCoordinator.Reserve(store, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Pending, GardenLandActionAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Confirmed, GardenLandActionAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new GardenLandActionAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(GardenLandActionAttemptFileStatus.Valid, read.Status);
        Assert.Equal(GardenLandActionAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_land_action_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandActionAttemptCoordinator.Reserve(store, 1, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1000));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted, GardenLandActionAttemptCoordinator.Reserve(store, 2, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable, GardenLandActionAttemptCoordinator.Reserve(store, 1, "2026-12-28", GardenLandActionKind.SpeedUpFree, 3, 0, 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        GardenLandActionAttemptCoordinator.Reserve(store, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000);
        GardenLandActionAttemptCoordinator.Reserve(store, 2, "2026-12-28", GardenLandActionKind.Water, 6, 0, 1000);
        GardenLandActionAttemptCoordinator.MarkPending(store, 1);
        GardenLandActionAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Rejected, GardenLandActionAttemptCoordinator.MarkRejected(store, 1, GardenLandActionRejectionCategory.SeedUnavailable));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.LockedUnknown, GardenLandActionAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.NotPending, GardenLandActionAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new GardenLandActionAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandActionAttemptCoordinator.Reserve(store, 5, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, GardenLandActionAttemptCoordinator.Reserve(store, 2, "2026-12-28", GardenLandActionKind.Water, 6, 0, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandActionAttemptCoordinator.Reserve(store, 6, "2026-12-28", GardenLandActionKind.Water, 6, 0, 1001));
        var read = store.Read();
        Assert.Equal(GardenLandActionAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void substitute_store_runs_lifecycle_and_maps_busy_and_write_failure()
    {
        var store = new InMemoryActionAttemptStore();
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandActionAttemptCoordinator.Reserve(store, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000));
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable, GardenLandActionAttemptCoordinator.Reserve(store, 2, "2026-12-28", GardenLandActionKind.Water, 6, 0, 1001));
        }
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Pending, GardenLandActionAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Confirmed, GardenLandActionAttemptCoordinator.MarkConfirmed(store, 1));
        store.FailWrites = true;
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable, GardenLandActionAttemptCoordinator.Reserve(store, 2, "2026-12-28", GardenLandActionKind.Water, 6, 0, 1001));
    }

    private sealed class InMemoryActionAttemptStore : IGardenLandActionAttemptStore
    {
        private GardenLandActionAttemptLedger? _ledger;
        private bool _leaseHeld;
        public bool FailWrites { get; set; }
        public GardenLandActionAttemptFileRead Read() => _ledger is null
            ? new(GardenLandActionAttemptFileStatus.Missing, null, null)
            : new(GardenLandActionAttemptFileStatus.Valid, _ledger, null);
        public void Write(GardenLandActionAttemptLedger ledger)
        {
            if (FailWrites) throw new IOException("in-memory substitute write failure");
            _ledger = ledger;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "substitute lease held"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new SubstituteLease(() => _leaseHeld = false);
        }
        private sealed class SubstituteLease(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}