using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptCoordinatorTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "free-water-attempt-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void full_lifecycle_persists_and_second_reserve_for_same_slot_blocked()
    {
        var path = TempPath();
        var store = new FreeWaterAttemptFileStore(path);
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
        var store = new FreeWaterAttemptFileStore(path);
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
        var store = new FreeWaterAttemptFileStore(path);
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, FreeWaterAttemptCoordinator.Reserve(store, 1, "2026-12-28", 0, 1000));
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.MarkPending(store, 1));
        }
        File.WriteAllText(path, "corrupt");
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, FreeWaterAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1, 1000));
        File.Delete(path);
    }
}
