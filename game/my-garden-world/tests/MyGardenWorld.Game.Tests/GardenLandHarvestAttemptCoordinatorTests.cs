using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandHarvestAttemptCoordinatorTests
{
    private static GardenLandHarvestAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "harvest-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandHarvestAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1001, 1000));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Pending, GardenLandHarvestAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Confirmed, GardenLandHarvestAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new GardenLandHarvestAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(GardenLandHarvestAttemptFileStatus.Valid, read.Status);
        Assert.Equal(GardenLandHarvestAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_land_day_is_land_day_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandHarvestAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1001, 1000));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted, GardenLandHarvestAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1001, 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable, GardenLandHarvestAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1001, 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        GardenLandHarvestAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1001, 1000);
        GardenLandHarvestAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1002, 1000);
        GardenLandHarvestAttemptCoordinator.MarkPending(store, 1);
        GardenLandHarvestAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Rejected, GardenLandHarvestAttemptCoordinator.MarkRejected(store, 1, GardenLandHarvestRejectionCategory.LandNotMature));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LockedUnknown, GardenLandHarvestAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.NotPending, GardenLandHarvestAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new GardenLandHarvestAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandHarvestAttemptCoordinator.Reserve(store, 5, "2026-12-28", 1001, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, GardenLandHarvestAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1002, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved, GardenLandHarvestAttemptCoordinator.Reserve(store, 6, "2026-12-28", 1002, 1001));
        var read = store.Read();
        Assert.Equal(GardenLandHarvestAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}