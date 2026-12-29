using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WaterwheelBucketAttemptCoordinatorTests
{
    private static WaterwheelBucketAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "waterwheel-bucket-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Reserved, WaterwheelBucketAttemptCoordinator.Reserve(store, 1, "2026-12-28", 4, 1000));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Pending, WaterwheelBucketAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Confirmed, WaterwheelBucketAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new WaterwheelBucketAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(WaterwheelBucketAttemptFileStatus.Valid, read.Status);
        Assert.Equal(WaterwheelBucketAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_bucket_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Reserved, WaterwheelBucketAttemptCoordinator.Reserve(store, 1, "2026-12-28", 4, 1000));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.BucketDayAlreadyAttempted, WaterwheelBucketAttemptCoordinator.Reserve(store, 2, "2026-12-28", 4, 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketAttemptCoordinator.Reserve(store, 1, "2026-12-28", 4, 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        WaterwheelBucketAttemptCoordinator.Reserve(store, 1, "2026-12-28", 4, 1000);
        WaterwheelBucketAttemptCoordinator.Reserve(store, 2, "2026-12-28", 5, 1000);
        WaterwheelBucketAttemptCoordinator.MarkPending(store, 1);
        WaterwheelBucketAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Rejected, WaterwheelBucketAttemptCoordinator.MarkRejected(store, 1, WaterwheelBucketRejectionCategory.ServerRejected));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.LockedUnknown, WaterwheelBucketAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.NotPending, WaterwheelBucketAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new WaterwheelBucketAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Reserved, WaterwheelBucketAttemptCoordinator.Reserve(store, 5, "2026-12-28", 4, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, WaterwheelBucketAttemptCoordinator.Reserve(store, 2, "2026-12-28", 5, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Reserved, WaterwheelBucketAttemptCoordinator.Reserve(store, 6, "2026-12-28", 5, 1001));
        var read = store.Read();
        Assert.Equal(WaterwheelBucketAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void substitute_store_runs_lifecycle_and_maps_busy_and_write_failure()
    {
        var store = new InMemoryWaterwheelBucketAttemptStore();
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Reserved, WaterwheelBucketAttemptCoordinator.Reserve(store, 1, "2026-12-28", 4, 1000));
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketAttemptCoordinator.Reserve(store, 2, "2026-12-28", 4, 1001));
        }
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Pending, WaterwheelBucketAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Confirmed, WaterwheelBucketAttemptCoordinator.MarkConfirmed(store, 1));
        var failingStore = new InMemoryWaterwheelBucketAttemptStore { FailWrites = true };
        Assert.Equal(WaterwheelBucketAttemptCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketAttemptCoordinator.Reserve(failingStore, 1, "2026-12-28", 4, 1000));
    }

    private sealed class InMemoryWaterwheelBucketAttemptStore : IWaterwheelBucketAttemptStore
    {
        private WaterwheelBucketAttemptLedger? _ledger;
        private bool _leaseHeld;
        public bool FailWrites { get; set; }
        public WaterwheelBucketAttemptFileRead Read() => _ledger is null
            ? new(WaterwheelBucketAttemptFileStatus.Missing, null, null)
            : new(WaterwheelBucketAttemptFileStatus.Valid, _ledger, null);
        public void Write(WaterwheelBucketAttemptLedger ledger)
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
