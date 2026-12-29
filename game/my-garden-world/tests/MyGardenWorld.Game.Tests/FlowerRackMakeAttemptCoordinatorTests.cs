using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackMakeAttemptCoordinatorTests
{
    private static FlowerRackMakeAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "flower-rack-make-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackMakeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 42, 1000));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Pending, FlowerRackMakeAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Confirmed, FlowerRackMakeAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new FlowerRackMakeAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(FlowerRackMakeAttemptFileStatus.Valid, read.Status);
        Assert.Equal(FlowerRackMakeAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_art_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackMakeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 42, 1000));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted, FlowerRackMakeAttemptCoordinator.Reserve(store, 2, "2026-12-28", 42, 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerRackMakeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 42, 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        FlowerRackMakeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 42, 1000);
        FlowerRackMakeAttemptCoordinator.Reserve(store, 2, "2026-12-28", 43, 1000);
        FlowerRackMakeAttemptCoordinator.MarkPending(store, 1);
        FlowerRackMakeAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Rejected, FlowerRackMakeAttemptCoordinator.MarkRejected(store, 1, FlowerRackMakeRejectionCategory.MaterialShortage));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.LockedUnknown, FlowerRackMakeAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.NotPending, FlowerRackMakeAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new FlowerRackMakeAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackMakeAttemptCoordinator.Reserve(store, 5, "2026-12-28", 42, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, FlowerRackMakeAttemptCoordinator.Reserve(store, 2, "2026-12-28", 43, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackMakeAttemptCoordinator.Reserve(store, 6, "2026-12-28", 43, 1001));
        var read = store.Read();
        Assert.Equal(FlowerRackMakeAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}