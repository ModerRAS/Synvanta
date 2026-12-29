using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptCoordinatorTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "free-water-attempt-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void full_lifecycle_persists_and_second_reserve_for_same_slot_blocked()
    {
        var path = TempPath();
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 1, "2026-12-28", 0, 1000));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted, FreeWaterAttemptCoordinator.Reserve(store, 2, "2026-12-28", 0, 1000));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Pending, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Confirmed, FreeWaterAttemptCoordinator.MarkConfirmed(store, 1));
        var read = store.Read();
        Assert.Equal(FreeWaterAttemptFileStatus.Valid, read.Status);
        Assert.Equal(FreeWaterAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.NotPending, FreeWaterAttemptCoordinator.MarkLockedUnknown(store, 1));
        File.Delete(path);
    }

    [Fact]
    public void reserve_missing_file_starts_from_empty_and_reject_records_category()
    {
        var path = TempPath();
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 1, "2026-12-28", 2, 1000));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Pending, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Rejected, FreeWaterAttemptCoordinator.MarkRejected(store, 1, FreeWaterRejectionCategory.ServerRejected));
        var read = store.Read();
        Assert.Equal(FreeWaterAttemptPhase.Rejected, read.Ledger!.Entries[0].Phase);
        Assert.Equal((int)FreeWaterRejectionCategory.ServerRejected, read.Ledger.Entries[0].Rejection);
        File.Delete(path);
    }

    [Fact]
    public void held_lease_makes_operations_unavailable_and_corrupt_file_fails_closed()
    {
        var path = TempPath();
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 1, "2026-12-28", 0, 1000));
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        }
        File.WriteAllText(path, "corrupt");
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1, 1000));
        File.Delete(path);
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new FreeWaterAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 5, "2026-12-28", 0, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, FreeWaterAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 6, "2026-12-29", 1, 1001));
        var read = store.Read();
        Assert.Equal(FreeWaterAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void substitute_store_runs_lifecycle_and_maps_busy_and_write_failure()
    {
        var store = new InMemoryFreeWaterAttemptStore();
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 1, "2026-12-28", 0, 1000));
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        }
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Pending, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Confirmed, FreeWaterAttemptCoordinator.MarkConfirmed(store, 1));
        store.FailWrites = true;
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.Reserve(store, 2, "2026-12-29", 1, 1001));
    }

    private sealed class InMemoryFreeWaterAttemptStore : IFreeWaterAttemptStore
    {
        private FreeWaterAttemptLedger? _ledger;
        private bool _leaseHeld;
        public bool FailWrites { get; set; }
        public FreeWaterAttemptFileRead Read() => _ledger is null
            ? new(FreeWaterAttemptFileStatus.Missing, null, null)
            : new(FreeWaterAttemptFileStatus.Valid, _ledger, null);
        public bool Write(FreeWaterAttemptLedger? ledger)
        {
            if (FailWrites || ledger is null) return false;
            _ledger = ledger;
            return true;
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
